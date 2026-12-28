using SkiaSharp;
using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;

namespace VisualMusic.Rendering.Tests;

public sealed class LayerPassTests
{
    [Fact]
    public void CoverAndTransformUseTheSameAnchorAfterSeeking()
    {
        var size = new SKSizeI(960, 540);
        var rect = LayerPass.Cover(new(1080, 1080), size);
        Assert.Equal(-210, rect.Top);
        var transform = new ClipTransform { X = 96, AnchorX = .25, ScaleX = 2, Rotation = 45 };
        var anchor = LayerPass.Matrix(transform, size).MapPoint(240, 270);
        Assert.Equal(336, anchor.X, 3);
        Assert.Equal(270, anchor.Y, 3);
        Assert.Equal(anchor, LayerPass.Matrix(transform, size).MapPoint(240, 270));
    }

    [Fact]
    public void GroupOpacityIsAppliedOnceAfterItsChildren()
    {
        using var bitmap = new SKBitmap(32, 32);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Blue);
        using var red = new SKPaint { Color = SKColors.Red };
        LayerPass.Apply(canvas, new(32, 32), new() { Opacity = .5 }, layer =>
        {
            layer.DrawRect(0, 0, 32, 32, red);
            layer.DrawRect(0, 0, 32, 32, red);
        });
        Assert.InRange(bitmap.GetPixel(5, 5).Red, (byte)127, (byte)128);
    }

    [Fact]
    public void ParticlePositionsAreRestoredAfterBackwardSeek()
    {
        using var bitmap = new SKBitmap(480, 270);
        using var canvas = new SKCanvas(bitmap);
        SKColor[] Draw(int index)
        {
            canvas.Clear();
            LayerPass.Particles(canvas, new(index, new(60)), new(480, 270), 0xFFFFFFFF, .8f, 123);
            return bitmap.Pixels;
        }
        var before = Draw(180);
        Assert.NotEqual(before, Draw(190));
        Assert.Equal(before, Draw(180));
    }

    [Fact]
    public void AlphaMaskClipsTheLayerWithoutClearingTheBackground()
    {
        using var bitmap = new SKBitmap(100, 100);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Blue);
        LayerPass.Mask(canvas,
            target => GeometryPass.Draw(target, [new(0, 0, 100, 100, 0xFFFF0000)]),
            target => GeometryPass.Draw(target, [new(0, 0, 100, 100, 0xFFFFFFFF) { Shape = ShapeKind.Ellipse }]));
        Assert.Equal(SKColors.Red, bitmap.GetPixel(50, 50));
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(1, 1));
    }
}
