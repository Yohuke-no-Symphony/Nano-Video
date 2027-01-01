using System.Collections.Concurrent;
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
        lock (gate)
        {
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
                    DrainPictures();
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
        lock (poolGate)
        {
            for (var i = available.Count - 1; i >= 0; --i)
            {
                var item = available[i];
                if (item.Info == info)
                {
                    available.RemoveAt(i);
                    cached -= info.BytesSize;
                    return new(this, item.Texture, info);
                }
            }
        }
        var texture = backend.Allocate(info);
        return texture == 0 ? null : new(this, texture, info);
    }

    internal void Return(nint texture, SKImageInfo info, bool failed)
    {
        lock (poolGate)
        {
            if (!failed && !closed && info.BytesSize <= budget)
            {
                while (cached + info.BytesSize > budget)
                {
                    var item = available[0];
                    available.RemoveAt(0);
                    cached -= item.Info.BytesSize;
                    backend.Release(item.Texture);
                }
                available.Add((texture, info));
                cached += info.BytesSize;
                return;
            }
        }
        backend.Release(texture);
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

    private void DrainPictures()
    {
        while (retiredPictures.TryDequeue(out var picture))
        {
            picture.Dispose();
        }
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
            }
            backend.Dispose();
        }
    }
}
