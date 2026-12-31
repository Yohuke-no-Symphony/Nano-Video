using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Pipeline;

// Handles only immutable bitmap sampling and geometric transforms. Masks, materials and nonstandard blending use the ordinary composition path.
internal sealed class ImageLayer(Action<SKCanvas> source, ImageRasterKey? key = null)
{
    private const int PIXELS_PER_STRIP = 512 * 1024;

    internal ImageRasterKey? Key { get; } = key;

    internal void Draw(SKCanvas canvas) => source(canvas);

    internal Action<SKCanvas> Transform(ClipTransform geometry, SKSizeI size)
    {
        if (LayerPass.Matrix(geometry, size).IsIdentity)
        {
            return Draw;
        }
        Action<SKCanvas> transformed = canvas => LayerPass.Apply(canvas, size, geometry, source);
        // Clipping can change pixel coverage along rotated edges. Rasterize the entire image.
        if (geometry.Rotation != 0)
        {
            return transformed;
        }
        // A second non-identity transform would require preserving both operations and their rounding.
        ImageRasterKey? next = Key is { Transform: null } current ? current with { Transform = geometry } : null;
        return new ImageLayer(transformed, next).Draw;
    }

    internal bool TryRasterize(SKSurface surface, SKSizeI size)
    {
        var count = Math.Min(Math.Min(Environment.ProcessorCount, size.Height),
            (int)((long)size.Width * size.Height / PIXELS_PER_STRIP));
        if (count < 2)
        {
            return false;
        }
        using var pixels = surface.PeekPixels();
        if (pixels is null)
        {
            return false;
        }
        var info = pixels.Info;
        var address = pixels.GetPixels();
        var stride = pixels.RowBytes;
        // Give each thread its own canvas and disjoint integer rows. Preserve the origin, full dimensions and sampling matrix to keep subpixel rounding consistent.
        Parallel.For(0, count, i =>
        {
            var start = (int)((long)i * size.Height / count);
            var end = (int)((long)(i + 1) * size.Height / count);
            using var view = SKSurface.Create(info, address, stride);
            view.Canvas.ClipRect(new SKRect(0, start, size.Width, end));
            source(view.Canvas);
        });
        return true;
    }
}
