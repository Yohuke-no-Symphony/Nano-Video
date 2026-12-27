using SkiaSharp;
using VisualMusic.Core.Frames;
using VisualMusic.Core.Projects;

namespace VisualMusic.Rendering.Tests;

public sealed class LayerPassTests
{
    [Fact]
    public void CenteredTransitionLeavesChapterTimeIntactAndRestoresCameraOnSeek()
    {
        SceneDefinition[] scenes =
        [
            new(Guid.NewGuid(), "序章", 0),
            new(Guid.NewGuid(), "钟针", 10)
            {
                Drift = .01f, AnchorX = .7f, AnchorY = .3f, TransitionSeconds = 2, CenteredTransition = true
            }
        ];
        var lead = SceneSample.At(scenes, 9.5, 20);
        Assert.Equal(0, lead.Index);
        Assert.Equal(.15625f, lead.Background(scenes, 20).Opacity);
        Assert.Equal(.5f, SceneSample.At(scenes, 10, 20).Opacity);
        Assert.Equal(1f, SceneSample.At(scenes, 11, 20).Opacity);
        var artwork = new SKSizeI(3840, 2160);
        var output = new SKSizeI(1920, 1080);
        var later = SceneSample.At(scenes, 17, 20);
        var rect = later.Camera(artwork, output);
        var anchor = later.Anchor(artwork, output);
        Assert.Equal(rect.Left + rect.Width * .7f, anchor.X * output.Width, 3);
        Assert.NotEqual(anchor, SceneSample.At(scenes, 12, 20).Anchor(artwork, output));
        Assert.Equal(anchor, SceneSample.At(scenes, 17, 20).Anchor(artwork, output));
    }

    [Fact]
    public void AnchorFollowsCenterCropAndCameraAcrossSceneBoundaries()
    {
        SceneDefinition[] scenes =
        [
            new(Guid.NewGuid(), "一", 0),
            new(Guid.NewGuid(), "二", 5)
            {
                EndZoom = 2, PanX = .1f, AnchorX = .25f, AnchorY = .5f, TransitionSeconds = 1
            }
        ];
        Assert.Equal("一", SceneSample.At(scenes, 4.999, 10).Scene.Title);
        Assert.Equal(0, SceneSample.At(scenes, 5, 10).Opacity);
        Assert.Equal(.5f, SceneSample.At(scenes, 5.5, 10).Opacity);
        var last = SceneSample.At(scenes, 10, 10);
        var anchor = last.Anchor(new(1920, 1080), new(960, 540));
        Assert.Equal(.1f, anchor.X, 4);
        Assert.Equal(.5f, anchor.Y, 4);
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
