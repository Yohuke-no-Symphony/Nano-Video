using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class MotionLayerTests
{
    [Fact]
    public void EllipticalGradientUsesBothRadiiAndAppliesAlphaOnce()
    {
        using var bitmap = new SKBitmap(201, 101);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        ShapePass.Draw(canvas, new(0, 0, 201, 101), new()
        {
            Kind = VectorKind.Ellipse, Fill = 0x80FF0000, GradientEnd = 0x00FF0000, Radial = true
        });
        Assert.InRange((int)bitmap.GetPixel(100, 50).Alpha, 126, 129);
        Assert.InRange((int)bitmap.GetPixel(150, 50).Alpha, 62, 66);
        Assert.InRange((int)bitmap.GetPixel(100, 75).Alpha, 62, 66);
        Assert.InRange((int)bitmap.GetPixel(100, 0).Alpha, 0, 3);
    }

    [Fact]
    public void TransparentPaddingDoesNotChangeAnchorOrVisibleSize()
    {
        using var bitmap = new SKBitmap(120, 60);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint { Color = SKColors.White };
        canvas.DrawRect(42, 14, 20, 10, paint);
        using var image = SKImage.FromBitmap(bitmap);
        var area = LayerLayout.AlphaBounds(image);
        Assert.Equal(new SKRect(42, 14, 62, 24), area);
        var layout = LayerLayout.Place(new(200, 100), new(80, 80, ImageFit.Visible), new(120, 60), area);
        Assert.Equal(new SKRect(60, 30, 140, 70), layout.Bounds);
        Assert.Equal(60, layout.Image.Left + 42 * 4);
        canvas.Clear(SKColors.Transparent);
        using var empty = SKImage.FromBitmap(bitmap);
        Assert.Equal(new SKRect(0, 0, 120, 60), LayerLayout.AlphaBounds(empty));
    }

    [Fact]
    public void GlyphRevealKeepsCombiningMarksAndIsReversible()
    {
        var text = new TextLayer("a\u0301夜半🌙") { FontSize = 36, Rise = 10 };
        Assert.Equal(4, TextPass.Elements(text.Content).Length);
        using var bitmap = new SKBitmap(200, 100);
        using var canvas = new SKCanvas(bitmap);
        byte[] Draw(double progress)
        {
            canvas.Clear(SKColors.Transparent);
            TextPass.Draw(canvas, new(0, 0, 200, 100), text with { Reveal = progress });
            return bitmap.Bytes;
        }
        var first = Draw(.45);
        Assert.Contains(first, x => x > 0);
        Assert.DoesNotContain(Draw(0), x => x > 0);
        Assert.NotEqual(first, Draw(1));
        Assert.Equal(first, Draw(.45));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MasksAreLocalAndCanInvert(bool invert)
    {
        using var bitmap = new SKBitmap(80, 80);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        var mask = new LayerMask { Width = 20, Height = 60, Inverted = invert };
        ShapePass.Mask(canvas, new(0, 0, 80, 80), mask, target => target.DrawColor(SKColors.Red));
        Assert.Equal(invert ? 0 : 255, bitmap.GetPixel(40, 40).Alpha);
        Assert.Equal(invert ? 255 : 0, bitmap.GetPixel(5, 40).Alpha);
    }
}
