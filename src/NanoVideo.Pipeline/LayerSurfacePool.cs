using System.Diagnostics;
using SkiaSharp;
using NanoVideo.Localization;
using NanoVideo.Rendering;

namespace NanoVideo.Pipeline;

internal sealed class LayerSurfacePool(SKSizeI logical) : IDisposable
{
    private const long CACHE_BYTES = 96L * 1024 * 1024;
    private const int MAX_SURFACES = 4;
    private readonly List<(SKSizeI Size, SKSurface Surface, ImageRasterKey? Key, SKImage? Snapshot)> available = [];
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
        if (GpuRenderSession.Current is { } gpu)
        {
            var info = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var input = gpu.RenderImage(info, canvas =>
            {
                if (size != logical)
                {
                    canvas.Scale(size.Width / (float)logical.Width, size.Height / (float)logical.Height);
                }
                layer(canvas);
            });
            if (profile is not null)
            {
                profile.RasterInput = nested + Stopwatch.GetElapsedTime(started);
            }
            use(input);
            return;
        }
        var image = layer.Target as ImageLayer;
        var key = image?.Key;
        SKSurface? surface = null;
        SKImage? snapshot = null;
        lock (available)
        {
            var reuse = -1;
            for (var i = available.Count - 1; i >= 0; i--)
            {
                var candidate = available[i];
                if (candidate.Size != size)
                {
                    continue;
                }
                if (key == candidate.Key)
                {
                    reuse = i;
                    snapshot = candidate.Snapshot;
                    break;
                }
                if (candidate.Key is null || candidate.Key?.Source == key?.Source ||
                    available.Count >= MAX_SURFACES || cachedBytes + Bytes(size) > CACHE_BYTES)
                {
                    reuse = i;
                }
            }
            if (reuse >= 0)
            {
                surface = available[reuse].Surface;
                if (snapshot is null)
                {
                    available[reuse].Snapshot?.Dispose();
                }
                available.RemoveAt(reuse);
                cachedBytes -= Bytes(size);
            }
        }
        // Match the material sampler's upload format to avoid allocating a temporary bitmap to swap red and blue each frame.
        surface ??= SKSurface.Create(new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul))
            ?? throw new InvalidOperationException(LanguageCatalog.Get("PipelineShaderInput"));
        try
        {
            if (snapshot is null)
            {
                using (var restore = new SKAutoCanvasRestore(surface.Canvas))
                {
                    surface.Canvas.Clear(SKColors.Transparent);
                    if (size != logical)
                    {
                        surface.Canvas.Scale(size.Width / (float)logical.Width, size.Height / (float)logical.Height);
                    }
                    if (size != logical || image is null || !image.TryRasterize(surface, size))
                    {
                        layer(surface.Canvas);
                    }
                }
                snapshot = surface.Snapshot();
            }
            else if (profile is not null)
            {
                profile.ImageInputHits++;
            }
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
                    while (available.Count >= MAX_SURFACES || cachedBytes + Bytes(size) > CACHE_BYTES)
                    {
                        cachedBytes -= Bytes(available[0].Size);
                        available[0].Snapshot?.Dispose();
                        available[0].Surface.Dispose();
                        available.RemoveAt(0);
                    }
                    // The surface and its snapshot share pixels. Drop the snapshot before writing to the surface again.
                    if (key is null)
                    {
                        snapshot?.Dispose();
                        snapshot = null;
                    }
                    available.Add((size, surface, key, snapshot));
                    cachedBytes += Bytes(size);
                }
                else
                {
                    snapshot?.Dispose();
                    surface.Dispose();
                }
            }
        }
    }

    public void Dispose()
    {
        lock (available)
        {
            foreach (var (_, surface, _, snapshot) in available)
            {
                snapshot?.Dispose();
                surface.Dispose();
            }
            available.Clear();
            cachedBytes = 0;
        }
    }
}
