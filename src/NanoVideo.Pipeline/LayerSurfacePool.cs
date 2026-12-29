using SkiaSharp;
using NanoVideo.Localization;

namespace NanoVideo.Pipeline;

internal sealed class LayerSurfacePool(SKSizeI logical) : IDisposable
{
    private const long CACHE_BYTES = 96L * 1024 * 1024;
    private readonly List<(SKSizeI Size, SKSurface Surface)> available = [];
    private long cachedBytes;

    private static long Bytes(SKSizeI size) => size.Width * (long)size.Height * 4;

    public void WithInput(Action<SKCanvas>? layer, Action<SKImage?> use, SKSizeI? raster = null)
    {
        if (layer is null)
        {
            use(null);
            return;
        }
        var size = raster ?? logical;
        SKSurface? surface = null;
        lock (available)
        {
            for (var i = available.Count - 1; i >= 0; i--)
            {
                if (available[i].Size == size)
                {
                    surface = available[i].Surface;
                    available.RemoveAt(i);
                    cachedBytes -= Bytes(size);
                    break;
                }
            }
        }
        surface ??= SKSurface.Create(new SKImageInfo(size.Width, size.Height))
            ?? throw new InvalidOperationException(LanguageCatalog.Get("PipelineShaderInput"));
        try
        {
            using (var restore = new SKAutoCanvasRestore(surface.Canvas))
            {
                surface.Canvas.Clear(SKColors.Transparent);
                if (size != logical)
                {
                    surface.Canvas.Scale(size.Width / (float)logical.Width, size.Height / (float)logical.Height);
                }
                layer(surface.Canvas);
            }
            using var snapshot = surface.Snapshot();
            use(snapshot);
        }
        finally
        {
            lock (available)
            {
                if (Bytes(size) <= CACHE_BYTES)
                {
                    // 各种质量共用同一预算，旧尺寸逐渐让位给当前尺寸。
                    while (available.Count >= 4 || cachedBytes + Bytes(size) > CACHE_BYTES)
                    {
                        cachedBytes -= Bytes(available[0].Size);
                        available[0].Surface.Dispose();
                        available.RemoveAt(0);
                    }
                    available.Add((size, surface));
                    cachedBytes += Bytes(size);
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
            foreach (var (_, surface) in available)
            {
                surface.Dispose();
            }
            available.Clear();
            cachedBytes = 0;
        }
    }
}
