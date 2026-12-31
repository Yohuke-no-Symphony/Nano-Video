using NanoVideo.Core.Vfx;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class VfxBatchSamplingTests
{
    [Fact]
    public void ReducedBatchPreservesLogicalPositionsAndScalesExactlyOnce() => Check(ShaderBackend.Cpu);

    [MetalFact]
    public void HardwareBatchPreservesLogicalPositionsAndScalesExactlyOnce() => Check(ShaderBackend.Gpu);

    private static void Check(ShaderBackend backend)
    {
        var settings = new VfxSettings
        {
            Burst = 1, Rate = 0, Radius = .125, Origin = new(.75, .25), Glow = .25, Color = 0xFFFFB080
        };
        var frame = new VfxSimulation().Seek(0, _ => settings);
        using var renderer = new VfxBatchRenderer(backend);
        var size = new SKSizeI(256, 128);
        using var output = new SKBitmap(size.Width, size.Height);
        using var canvas = new SKCanvas(output);
        canvas.Clear(SKColors.Transparent);
        renderer.Draw(canvas, size, frame);
        var full = output.Pixels;
        foreach (var divisor in new[] { 2, 4 })
        {
            var raster = new SKSizeI(size.Width / divisor, size.Height / divisor);
            using var reference = new SKBitmap(raster.Width, raster.Height);
            using var reduced = new SKCanvas(reference);
            reduced.Clear(SKColors.Transparent);
            renderer.Draw(reduced, raster, frame);
            var expected = reference.Pixels;
            reduced.Clear(SKColors.Transparent);
            reduced.Scale(1f / divisor);
            renderer.Draw(reduced, size, raster, frame);
            Assert.Equal(expected, reference.Pixels);
            canvas.Clear(SKColors.Transparent);
            using var image = SKImage.FromBitmap(reference);
            canvas.DrawImage(image, SKRect.Create(size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear));
            var expanded = output.Pixels;
            canvas.Clear(SKColors.Transparent);
            renderer.Draw(canvas, size, raster, frame);
            Assert.Equal(expanded, output.Pixels);
            Assert.NotEqual(full, output.Pixels);
            Assert.Equal(255, output.GetPixel(192, 32).Alpha);
            Assert.Equal(0, output.GetPixel(48, 8).Alpha);
        }
        canvas.Clear(SKColors.Transparent);
        renderer.Draw(canvas, size, frame);
        Assert.Equal(full, output.Pixels);
    }
}
