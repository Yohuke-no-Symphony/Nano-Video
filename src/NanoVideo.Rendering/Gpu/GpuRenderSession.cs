using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>Serializes context access and tracks completion independently of texture consumers.</summary>
public sealed class GpuRenderSession : IDisposable
{
    private static readonly AsyncLocal<GpuRenderSession?> current = new();
    private readonly Lock gate = new();
    private readonly Lock poolGate = new();
    private readonly GpuDevice backend;
    private readonly FrameSessionLifetime lifetime;
    private readonly ConcurrentQueue<SKPicture> retiredPictures = new();
    private readonly ConditionalWeakTable<SKImage, Tuple<nint, SKColorType>> inputs = new();
    private readonly List<(nint Texture, SKImageInfo Info)> available = [];
    private readonly long budget;
    private long cached;
    private int depth;
    private bool closed;
    private volatile GpuResourceTrace? trace;

    private GpuRenderSession(GpuDevice device, long budget)
    {
        backend = device;
        lifetime = new(Close);
        this.budget = budget;
        Run(() =>
        {
            backend.Context.SetResourceCacheLimit(budget);
            return true;
        });
    }

    public static GpuRenderSession? Current => current.Value;
    public static int MaxPendingFrames { get; } = Environment.GetEnvironmentVariable("NANOVIDEO_GPU_IN_FLIGHT") switch
    {
        "1" => 1,
        "3" => 3,
        _ => 2
    };
    public nint Device => backend.Device;
    public string Adapter => backend.Adapter;
    public IDisposable Acquire() => lifetime.Enter(default);

    /// <summary>Set a new trace per session. In-flight textures report their release to the trace that saw their rent.</summary>
    public GpuResourceTrace? Trace
    {
        get => trace;
        set
        {
            lock (poolGate)
            {
                value?.Pool(budget, cached);
                trace = value;
            }
        }
    }

    public static GpuRenderSession? TryCreate(long budget, out string? reason)
    {
        reason = null;
        if (Environment.GetEnvironmentVariable("NANOVIDEO_GPU_PIPELINE") == "0")
        {
            reason = "GPU pipeline disabled";
            return null;
        }
        GpuDevice? device = null;
        try
        {
            device = OperatingSystem.IsMacOS() ? new MetalRenderDevice() :
                OperatingSystem.IsWindows() ? new AngleRenderDevice() : throw new NotSupportedException();
            return new(device, budget);
        }
        catch (Exception error) when (error is NotSupportedException or DllNotFoundException or EntryPointNotFoundException
            or InvalidOperationException)
        {
            device?.Dispose();
            reason = error.Message;
            return null;
        }
    }

    public IDisposable Activate()
    {
        var scope = new GpuSessionScope(current, current.Value);
        current.Value = this;
        return scope;
    }

    // EGL current-context state and Metal autorelease pools are thread-local. No await may cross this boundary.
    internal T Run<T>(Func<T> work)
    {
        var metrics = trace;
        var start = metrics is null ? 0 : Stopwatch.GetTimestamp();
        lock (gate)
        {
            metrics?.Waited(start, pool: false);
            ObjectDisposedException.ThrowIf(closed, this);
            if (depth == 0)
            {
                backend.Enter();
            }
            depth++;
            try
            {
                if (depth == 1)
                {
                    DrainPictures(metrics);
                }
                return work();
            }
            finally
            {
                if (--depth == 0)
                {
                    backend.Leave();
                }
            }
        }
    }

    private GpuTexture? Rent(SKImageInfo info)
    {
        var metrics = trace;
        var start = metrics is null ? 0 : Stopwatch.GetTimestamp();
        lock (poolGate)
        {
            metrics?.Waited(start, pool: true);
            for (var i = available.Count - 1; i >= 0; --i)
            {
                var item = available[i];
                if (item.Info == info)
                {
                    available.RemoveAt(i);
                    cached -= info.BytesSize;
                    trace?.Pool(budget, cached);
                    return new(this, item.Texture, info, reused: true);
                }
            }
        }
        var texture = backend.Allocate(info);
        return texture == 0 ? null : new(this, texture, info);
    }

    internal void Return(nint texture, SKImageInfo info, bool failed)
    {
        nint[]? retired = null;
        var count = 0;
        var metrics = trace;
        var start = metrics is null ? 0 : Stopwatch.GetTimestamp();
        lock (poolGate)
        {
            metrics?.Waited(start, pool: true);
            if (!failed && !closed && info.BytesSize <= budget)
            {
                var remaining = cached;
                while (remaining + info.BytesSize > budget)
                {
                    remaining -= available[count++].Info.BytesSize;
                }
                // A large surface can evict many small ones. Detach the oldest entries in
                // one move and release their native references outside the shared pool lock.
                if (count > 0)
                {
                    retired = ArrayPool<nint>.Shared.Rent(count);
                    for (var i = 0; i < count; i++)
                    {
                        retired[i] = available[i].Texture;
                    }
                    available.RemoveRange(0, count);
                }
                available.Add((texture, info));
                cached = remaining + info.BytesSize;
                trace?.Pool(budget, cached);
                texture = 0;
            }
        }
        if (texture != 0)
        {
            backend.Release(texture);
        }
        if (retired is not null)
        {
            try
            {
                for (var i = 0; i < count; i++)
                {
                    backend.Release(retired[i]);
                }
            }
            finally
            {
                ArrayPool<nint>.Shared.Return(retired);
            }
        }
    }

    public SKImage? CreateTextureImage(SKImageInfo info, out nint texture)
    {
        nint pointer = 0;
        var image = Run(() =>
        {
            var frame = Rent(info);
            if (frame is null)
            {
                return null;
            }
            pointer = frame.Texture;
            return Import(frame.Texture, info, frame.Dispose);
        });
        texture = image is null ? 0 : pointer;
        return image;
    }

    public nint GetTexture(SKImage image) => inputs.TryGetValue(image, out var holder) ? holder.Item1 : 0;

    internal SKColorType GetTextureColor(SKImage image) =>
        inputs.TryGetValue(image, out var holder) ? holder.Item2 : image.ColorType;

    public SKImage? Import(nint texture, SKImageInfo info, Action release) => Run(() =>
    {
        using var binding = backend.Bind(texture, info, out var detach);
        if (binding is null)
        {
            release();
            return null;
        }
        var image = SKImage.FromTexture(backend.Context, binding, GRSurfaceOrigin.TopLeft, backend.Color(info.ColorType),
            info.AlphaType, null, static state => ((Action)state).Invoke(), (Action)(() =>
            {
                detach?.Invoke();
                release();
            }));
        if (image is not null)
        {
            inputs.Add(image, new(texture, info.ColorType));
        }
        return image;
    });

    public GpuTexture Render(SKImageInfo info, Action<SKCanvas> draw) => Render(info, draw, false);

    /// <summary>Submits a frame. Consumers must await Ready before sampling or encoding its texture.</summary>
    public GpuTexture Submit(SKImageInfo info, Action<SKCanvas> draw) => Render(info, draw, true);

    private GpuTexture Render(SKImageInfo info, Action<SKCanvas> draw, bool publish) => Run(() =>
    {
        var frame = Rent(info) ?? throw new InvalidOperationException("GPU texture allocation failed");
        try
        {
            using var binding = backend.Bind(frame.Texture, info, out var detach);
            try
            {
                using var surface = binding is null ? null : SKSurface.Create(backend.Context, binding, GRSurfaceOrigin.TopLeft,
                    0, backend.Color(info.ColorType));
                if (surface is null)
                {
                    throw new InvalidOperationException("GPU render target unavailable");
                }
                if (publish)
                {
                    frame.KeepSessionAlive();
                }
                surface.Canvas.Clear();
                draw(surface.Canvas);
                var pending = publish && MaxPendingFrames > 1 && budget >= 2L * info.BytesSize;
                backend.Context.Flush(submit: true, synchronous: !pending);
                if (publish)
                {
                    frame.Track(pending ? backend.Signal() : null);
                }
                return frame;
            }
            finally
            {
                detach?.Invoke();
            }
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    });

    public SKImage RenderImage(SKImageInfo info, Action<SKCanvas> draw)
    {
        var frame = Render(info, draw);
        return Import(frame.Texture, info, frame.Dispose) ?? throw new InvalidOperationException("GPU image import failed");
    }

    /// <summary>Records an isolated layer for replay on this same context. It cannot be shared with a shader or another device.</summary>
    public void RecordLayer(SKCanvas destination, SKImageInfo info, Action<SKCanvas> draw) => Run(() =>
    {
        // Match the external render target's origin. Flipping a tall surface changes subpixel
        // coverage even when replaying the same commands. Skia schedules both layers together.
        using var surface = SKSurface.Create((GRRecordingContext)backend.Context, false,
            info.WithColorType(backend.Color(info.ColorType)), 0, GRSurfaceOrigin.TopLeft);
        if (surface is null)
        {
            using var isolated = RenderImage(info, draw);
            destination.DrawImage(isolated, 0, 0);
            return false;
        }
        surface.Canvas.Clear();
        draw(surface.Canvas);
        using var image = surface.Snapshot();
        destination.DrawImage(image, 0, 0);
        return true;
    });

    public SKImage Readback(GpuTexture frame)
    {
        frame.Ready.GetAwaiter().GetResult();
        return Run(() =>
        {
            using var image = Import(frame.Texture, frame.Info, frame.Retain().Dispose);
            return image?.ToRasterImage() ?? throw new InvalidOperationException("GPU readback failed");
        });
    }

    // A picture can own the last reference to an imported GrTexture. Releasing it mutates
    // the producer's resource cache, even when the window never replays the picture.
    internal void Retire(SKPicture picture) => retiredPictures.Enqueue(picture);

    private void DrainPictures(GpuResourceTrace? metrics)
    {
        if (!retiredPictures.TryDequeue(out var picture))
        {
            return;
        }
        var start = metrics is null ? 0 : Stopwatch.GetTimestamp();
        var count = 0;
        do
        {
            picture.Dispose();
            count++;
        }
        while (retiredPictures.TryDequeue(out picture));
        metrics?.Drained(start, count);
    }

    public void Dispose() => lifetime.Dispose();

    private void Close()
    {
        lock (gate)
        {
            if (closed)
            {
                return;
            }
            if (!retiredPictures.IsEmpty)
            {
                Run(static () => true);
            }
            lock (poolGate)
            {
                closed = true;
                foreach (var item in available)
                {
                    backend.Release(item.Texture);
                }
                available.Clear();
                cached = 0;
                trace?.Pool(budget, cached);
            }
            backend.Dispose();
        }
    }
}
