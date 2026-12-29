using SkiaSharp;
using NanoVideo.Localization;

namespace NanoVideo.Pipeline;

internal sealed class LayerSurfacePool : IDisposable
{
    private const long CACHE_BYTES = 96L * 1024 * 1024;
    private readonly Stack<SKSurface> available = [];
    private readonly SKImageInfo info;
    private readonly int capacity;

    public LayerSurfacePool(SKSizeI size)
    {
        info = new(size.Width, size.Height);
        capacity = (int)Math.Min(4, CACHE_BYTES / (size.Width * (long)size.Height * 4));
    }

    public void WithInput(Action<SKCanvas>? layer, Action<SKImage?> use)
    {
        if (layer is null)
        {
            use(null);
            return;
        }
        SKSurface? surface;
        lock (available)
        {
            available.TryPop(out surface);
        }
        surface ??= SKSurface.Create(info) ?? throw new InvalidOperationException(LanguageCatalog.Get("PipelineShaderInput"));
        try
        {
            using (var restore = new SKAutoCanvasRestore(surface.Canvas))
            {
                surface.Canvas.Clear(SKColors.Transparent);
                layer(surface.Canvas);
            }
            using var snapshot = surface.Snapshot();
            use(snapshot);
        }
        finally
        {
            lock (available)
            {
                if (available.Count < capacity)
                {
                    available.Push(surface);
                }
                else
                {
                    surface.Dispose();
                }
            }
        }
    }

    public void Dispose()
    {
        lock (available)
        {
            while (available.TryPop(out var surface))
            {
                surface.Dispose();
            }
        }
    }
}
