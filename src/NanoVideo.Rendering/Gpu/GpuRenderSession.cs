using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>One render context per consumer. Only immutable, completed native textures leave the session.</summary>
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

    internal void Return(nint texture, SKImageInfo info)
    {
        lock (poolGate)
        {
            if (!closed && info.BytesSize <= budget)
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

    public GpuTexture Render(SKImageInfo info, Action<SKCanvas> draw) => Run(() =>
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
                surface.Canvas.Clear();
                draw(surface.Canvas);
                backend.Context.Flush(submit: true, synchronous: true);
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

    public SKImage Readback(GpuTexture frame) => Run(() =>
    {
        using var image = Import(frame.Texture, frame.Info, frame.Retain().Dispose);
        return image?.ToRasterImage() ?? throw new InvalidOperationException("GPU readback failed");
    });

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
