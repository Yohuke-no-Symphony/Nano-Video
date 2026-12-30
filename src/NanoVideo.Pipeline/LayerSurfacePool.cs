using System.Diagnostics;
using SkiaSharp;
using NanoVideo.Localization;

namespace NanoVideo.Pipeline;

internal sealed class LayerSurfacePool(SKSizeI logical) : IDisposable
{
    private const long CACHE_BYTES = 96L * 1024 * 1024;
    private readonly List<(SKSizeI Size, SKSurface Surface)> available = [];
    private long cachedBytes;

    private static long Bytes(SKSizeI size) => size.Width * (long)size.Height * 4;

    public void WithInput(Action<SKCanvas>? layer, Action<SKImage?> use, SKSizeI? raster = null, PreviewRender? profile = null)
    {
        if (layer is null)
        {
            use(null);
            return;
        }
        var size = raster ?? logical;
        if (layer.Target is VideoLayer video && video.Size == size)
        {
            if (profile is not null)
            {
                profile.DirectVideoInputs++;
            }
            using var input = video.Borrow();
            use(input);
            return;
        }
        var started = profile is null ? 0 : Stopwatch.GetTimestamp();
        var nested = profile?.RasterInput ?? default;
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
        // Match the material sampler's upload format to avoid allocating a temporary bitmap to swap red and blue each frame.
        surface ??= SKSurface.Create(new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul))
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
                if (size != logical || layer.Target is not ImageLayer image || !image.TryRasterize(surface, size))
                {
                    layer(surface.Canvas);
                }
            }
            using var snapshot = surface.Snapshot();
            if (profile is not null)
            {
                profile.RasterInput = nested + Stopwatch.GetElapsedTime(started);
            }
            use(snapshot);
        }
        finally
        {
            lock (available)
            {
                if (Bytes(size) <= CACHE_BYTES)
                {
                    // All quality levels share a budget. Buffers for the current size gradually replace older sizes.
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
