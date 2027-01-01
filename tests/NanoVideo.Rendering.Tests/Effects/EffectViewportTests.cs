using NanoVideo.Rendering.Effects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests.Effects;

public sealed class EffectViewportTests
{
    [Theory]
    [InlineData(400, 800)]
    [InlineData(800, 400)]
    [InlineData(500, 500)]
    public void FitsForegroundAndCoversBackgroundWithoutStretching(int width, int height)
    {
        using var pixels = new SKBitmap(width, height);
        using var canvas = new SKCanvas(pixels);
        var settings = new Dictionary<string, string>();
        foreach (var cover in new[] { false, true })
        {
            using var save = new SKAutoCanvasRestore(canvas);
            EffectViewport.Apply(canvas, new(width, height), settings, cover);
            var matrix = canvas.TotalMatrix;
            var center = matrix.MapPoint(960, 540);
            Assert.Equal(width * .5f, center.X, 3);
            Assert.Equal(height * .5f, center.Y, 3);
            Assert.Equal(matrix.ScaleX, matrix.ScaleY);
            var sx = width / 1920f;
            var sy = height / 1080f;
            Assert.Equal(cover ? Math.Max(sx, sy) : Math.Min(sx, sy), matrix.ScaleX);
        }
        settings["Viewport"] = "Stretch";
        EffectViewport.Apply(canvas, new(width, height), settings);
        Assert.Equal(width / 1920f, canvas.TotalMatrix.ScaleX);
        Assert.Equal(height / 1080f, canvas.TotalMatrix.ScaleY);
    }
}
