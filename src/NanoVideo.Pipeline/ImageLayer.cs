using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Pipeline;

// 只包含对不可变位图的采样和几何变换。蒙版、材质、非普通混合均交回正常的合成路径。
internal sealed class ImageLayer(Action<SKCanvas> source)
{
    private const int PIXELS_PER_STRIP = 512 * 1024;

    internal void Draw(SKCanvas canvas) => source(canvas);

    internal Action<SKCanvas> Transform(ClipTransform geometry, SKSizeI size)
    {
        if (LayerPass.Matrix(geometry, size).IsIdentity)
        {
            return Draw;
        }
        Action<SKCanvas> transformed = canvas => LayerPass.Apply(canvas, size, geometry, source);
        // 旋转后的斜边在不同裁剪范围内可能得到不同的覆盖率，必须整幅栅格化。
        return geometry.Rotation == 0 ? new ImageLayer(transformed).Draw : transformed;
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
        // 每个线程使用独立画布及互斥的整数行。保留原点、整幅尺寸与采样矩阵，避免改变亚像素舍入。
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
