using NanoVideo.Core.Vfx;
using NanoVideo.Graph;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class VfxRendererTests
{
    [Fact]
    public void ImageAlphaIsUsedForEmissionAndTexturesModulateTheParticle()
    {
        using var sprite = new SKBitmap(5, 3);
        sprite.Erase(SKColors.Transparent);
        sprite.SetPixel(2, 1, SKColors.Cyan);
        using var image = SKImage.FromBitmap(sprite);
        var mask = VfxRenderer.ReadMask(image);
        var emission = new VfxSettings { Burst = 100, Shape = VfxShape.Mask, EmitterMask = mask };
        var sampled = new VfxSimulation().Seek(0, _ => emission);
        Assert.Equal(100, sampled.Particles.Length);
        Assert.All(sampled.Particles, p =>
        {
            Assert.InRange(p.Position.X, .4, .6);
            Assert.InRange(p.Position.Y, 1d / 3, 2d / 3);
        });
        var particle = new VfxSettings { Burst = 1, Radius = .4, Color = 0xFFFFFF00 };
        var frame = new VfxSimulation().Seek(0, _ => particle);
        using var bitmap = new SKBitmap(65, 65);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        VfxRenderer.Draw(canvas, new(65, 65), frame, image);
        Assert.Equal(SKColors.Lime, bitmap.GetPixel(32, 32));
        Assert.Equal(0, bitmap.GetPixel(15, 15).Alpha);
        using var batch = new VfxBatchRenderer(ShaderBackend.Cpu);
        canvas.Clear(SKColors.Transparent);
        batch.Draw(canvas, new(65, 65), frame, image);
        Assert.InRange(bitmap.GetPixel(32, 32).Green, 253, 255);
        Assert.Equal(0, bitmap.GetPixel(15, 15).Alpha);
    }

    [Fact]
    public void InstancedQuadsAndSkiaAgreeOnPositionColorAndOpacity() => CheckSprites(ShaderBackend.Cpu);

    [MetalFact]
    public void HardwareInstancingMatchesSkia() => CheckSprites(ShaderBackend.Gpu);

    private static void CheckSprites(ShaderBackend backend)
    {
        var settings = new VfxSettings
        {
            Shape = VfxShape.Rectangle, Extent = new(.32, .21), Rate = 0, Burst = 12, Radius = .05,
            Color = 0xC0FF6080, EndColor = 0x336080FF, Velocity = new(.06, 0), Seed = 14
        };
        var frame = new VfxSimulation().Seek(.7, _ => settings);
        using var skia = new SKBitmap(128, 64);
        using var native = new SKBitmap(128, 64);
        using var canvas = new SKCanvas(skia);
        using var target = new SKCanvas(native);
        canvas.Clear(SKColors.Transparent);
        target.Clear(SKColors.Transparent);
        VfxRenderer.Draw(canvas, new(128, 64), frame);
        using var renderer = new VfxBatchRenderer(backend);
        renderer.Draw(target, new(128, 64), frame);
        foreach (var p in frame.Particles)
        {
            var x = (int)(p.Position.X * 128);
            var y = (int)(p.Position.Y * 64);
            var expected = skia.GetPixel(x, y);
            var actual = native.GetPixel(x, y);
            Assert.True(actual.Alpha > 0);
            Assert.InRange(Math.Abs(expected.Red - actual.Red), 0, 3);
            Assert.InRange(Math.Abs(expected.Alpha - actual.Alpha), 0, 6);
        }
        var error = skia.Pixels.Zip(native.Pixels, (a, b) => Math.Abs(a.Alpha - b.Alpha)).Average();
        Assert.InRange(error, 0, 1.5);
    }

    [Fact]
    public void SimplificationNeverChangesSimulationOrTheNextExactDraw()
    {
        foreach (var preset in VfxPresets.All)
        {
            var program = VfxGraphs.Compile(preset, []);
            var simulation = new VfxSimulation();
            var frame = simulation.Seek(.6, t => program.Evaluate(t));
            using var bitmap = new SKBitmap(400, 240);
            using var canvas = new SKCanvas(bitmap);
            SKColor[] Draw(bool simplified)
            {
                canvas.Clear(SKColors.Transparent);
                VfxRenderer.Draw(canvas, new(400, 240), frame, simplified: simplified);
                return bitmap.Pixels;
            }
            var full = Draw(false);
            Assert.Contains(full, p => p.Alpha > 0);
            Assert.NotEqual(full, Draw(true));
            Assert.Equal(full, Draw(false));
            Assert.Equal(frame.Particles, simulation.Seek(.6, t => program.Evaluate(t)).Particles);
        }
    }
}
