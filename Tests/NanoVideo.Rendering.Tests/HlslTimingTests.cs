using System.Diagnostics;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using SkiaSharp;
using Xunit.Abstractions;

namespace NanoVideo.Rendering.Tests;

public sealed class HlslTimingTests(ITestOutputHelper output)
{
    [MetalFact]
    public void CompareWarmOffscreenFilterIncludingSkiaCopies()
    {
        const int WIDTH = 1920;
        const int HEIGHT = 1080;
        const int SAMPLES = 60;
        using var source = new SKBitmap(WIDTH, HEIGHT, SKColorType.Rgba8888, SKAlphaType.Premul);
        source.Erase(new SKColor(20, 30, 40));
        using var image = SKImage.FromBitmap(source);
        using var result = new SKBitmap(WIDTH, HEIGHT, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
        foreach (var backend in new[] { ShaderBackend.Gpu, ShaderBackend.Cpu })
        {
            var start = Stopwatch.GetTimestamp();
            using var pass = new RuntimeEffectPass(HlslTemplates.FILTER, backend: backend);
            pass.Draw(canvas, new(WIDTH, HEIGHT), new(0, new(60)), 1, image);
            var first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var elapsed = new double[SAMPLES];
            for (var i = 0; i < SAMPLES; i++)
            {
                start = Stopwatch.GetTimestamp();
                pass.Draw(canvas, new(WIDTH, HEIGHT), new(i + 1, new(60)), 1, image);
                elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Assert.True(result.GetPixel(WIDTH / 2, (int)(HEIGHT * .66)).Green > 100);
            Array.Sort(elapsed);
            output.WriteLine($"{backend} first {first:F2} ms, median {(elapsed[29] + elapsed[30]) / 2:F2} ms, p95 {elapsed[56]:F2} ms");
        }
    }

    [MetalFact]
    public void CompareFourKMaterialWithTwoFloatIntermediates()
    {
        const int WIDTH = 3840;
        const int HEIGHT = 2160;
        const int SAMPLES = 20;
        var shader = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), shader)
        {
            Passes = [new(shader), new(shader), new(shader)]
        };
        using var source = new SKBitmap(WIDTH, HEIGHT, SKColorType.Rgba8888, SKAlphaType.Premul);
        source.Erase(new SKColor(20, 30, 40));
        source.SetImmutable();
        using var image = SKImage.FromBitmap(source);
        using var result = new SKBitmap(WIDTH, HEIGHT, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
        var values = new Dictionary<string, float[]>();
        var textures = new Dictionary<string, SKImage>();
        foreach (var backend in new[] { ShaderBackend.Gpu, ShaderBackend.Cpu })
        {
            var start = Stopwatch.GetTimestamp();
            using var program = new MaterialProgram(material, _ => HlslTemplates.FILTER, backend);
            program.Draw(canvas, new(WIDTH, HEIGHT), new(0, new(60)), image, null, values, textures, energy: .5f);
            var first = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var elapsed = new double[SAMPLES];
            for (var i = 0; i < SAMPLES; i++)
            {
                start = Stopwatch.GetTimestamp();
                program.Draw(canvas, new(WIDTH, HEIGHT), new(i + 1, new(60)), image, null, values, textures, energy: .5f);
                elapsed[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            Assert.InRange(result.GetPixel(WIDTH / 2, (int)(HEIGHT * .66)).Green, (byte)158, (byte)161);
            Array.Sort(elapsed);
            output.WriteLine($"{backend} 4K 3 passes first {first:F2} ms, median {(elapsed[9] + elapsed[10]) / 2:F2} ms, p95 {elapsed[18]:F2} ms");
        }
    }
}
