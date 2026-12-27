using SkiaSharp;
using VisualMusic.Core.Frames;
using VisualMusic.Rendering;

namespace VisualMusic.Rendering.Tests;

public sealed class GradientTests
{
    [Fact]
    public void RadialPaintUsesBothRadiiAndResetsForTheNextShape()
    {
        using var image = new SKBitmap(100, 64);
        using var canvas = new SKCanvas(image);
        canvas.Clear(SKColors.Blue);
        GeometryPass.Draw(canvas,
        [
            new(10, 12, 80, 40, 0xFFFFFFFF)
            {
                Gradient = new([0xFFFF0000, 0x00FF0000], [0, 1]),
                Additive = true
            },
            new(10, 12, 5, 5, 0xFF00FF00)
        ]);
        Assert.Equal(SKColors.Lime, image.GetPixel(12, 14));
        Assert.InRange(image.GetPixel(50, 32).Red, (byte)240, byte.MaxValue);
        Assert.Equal(255, image.GetPixel(50, 32).Blue);
        Assert.InRange(image.GetPixel(70, 32).Red, (byte)110, (byte)135);
        Assert.InRange(image.GetPixel(50, 42).Red, (byte)110, (byte)135);
        Assert.Equal(SKColors.Blue, image.GetPixel(11, 50));
    }

    [Fact]
    public void InvalidStopsFailBeforeNativeDrawing()
    {
        using var bitmap = new SKBitmap(16, 16);
        using var canvas = new SKCanvas(bitmap);
        var command = new DrawCommand(0, 0, 16, 16, uint.MaxValue)
        {
            Gradient = new([uint.MaxValue, 0], [.8f, .2f])
        };
        Assert.Throws<InvalidDataException>(() => GeometryPass.Draw(canvas, [command]));
    }
}
