using System.Diagnostics;
using NanoVideo.Core.Frames;
using SkiaSharp;
using Xunit.Abstractions;

namespace NanoVideo.Rendering.Tests;

public sealed class ShaderTransferTests(ITestOutputHelper output)
{
    private const string SOURCE = """
        Texture2D<float4> inputLayer;
        float energy;
        float4 PSMain(float4 p : SV_Position) : SV_Target
        {
            float4 pixel = inputLayer.Load(int3(p.xy, 0));
            return float4(pixel.r, energy, pixel.b, 1);
        }
        """;

    [Fact]
    public void OnlyCommittedSnapshotsCanBeReusedAcrossDraws()
    {
        using var pass = new RuntimeEffectPass(SOURCE, backend: ShaderBackend.Cpu);
        using var red = Solid(2, 2, SKColors.Red);
        using var blue = Solid(2, 2, SKColors.Blue);
        using var wide = Solid(4, 2, SKColors.Red);
        using var bitmap = new SKBitmap(2, 2);
        using var canvas = new SKCanvas(bitmap);
        var frame = new FrameContext(0, new(60));
        void Check(SKImage? input, SKColor expected, int uploaded, int reused)
        {
            var stats = new ShaderTransfers();
            pass.Draw(canvas, new(2, 2), frame, expected.Green / 255f, input, transfers: stats);
            Assert.All(bitmap.Pixels, color => Assert.Equal(expected, color));
            Assert.Equal(uploaded, stats.UploadedBytes);
            Assert.Equal(reused, stats.ReusedBytes);
            Assert.Equal(16, stats.ReadbackBytes);
        }

        Check(red, SKColors.Red, 16, 0);
        Check(red, SKColors.Yellow, 0, 16);
        using var history = new ShaderHistory();
        Assert.Throws<InvalidDataException>(() => history.Execute(0, false, ShaderBackend.Cpu, (batch, backend) =>
        {
            pass.RenderImage(new(2, 2), frame, 0, blue, recording: new(batch, backend, 0, true, new()));
            throw new InvalidDataException("The following pass failed before submission.");
        }));
        Check(blue, SKColors.Blue, 16, 0);
        Check(blue, SKColors.Cyan, 0, 16);
        Check(wide, SKColors.Red, 32, 0);
        Check(null, SKColors.Black, 4, 0);
        Check(red, SKColors.Red, 16, 0);
        Check(blue, SKColors.Blue, 16, 0);
    }

    [MetalFact]
    public void DeviceChangesRequireFreshUploadsEvenForPreviouslyCommittedSnapshots()
    {
        using var image = Solid(2, 2, SKColors.Red);
        using var pass = new RuntimeEffectPass(SOURCE);
        using var session = new ShaderHistory();
        void Submit(ShaderBackend backend, bool reuse)
        {
            var stats = new ShaderTransfers();
            using var result = session.Execute(0, false, backend, (batch, selected) =>
            {
                pass.RenderImage(new(2, 2), new(0, new(60)), 0, image, recording: new(batch, selected, 0, false, new()));
                return null;
            }, stats);
            Assert.Null(result);
            Assert.Equal(0, stats.ReadbackBytes);
            Assert.Equal(reuse ? 0 : 16, stats.UploadedBytes);
            Assert.Equal(reuse ? 16 : 0, stats.ReusedBytes);
        }
        Submit(ShaderBackend.Gpu, false);
        Submit(ShaderBackend.Gpu, true);
        Submit(ShaderBackend.Cpu, false);
        Submit(ShaderBackend.Cpu, true);
        Submit(ShaderBackend.Gpu, false);
    }

    [MetalFact]
    public void CompareRepeatedAndAlternatingImageUploads()
    {
        const int WIDTH = 1920;
        const int HEIGHT = 1080;
        const int COUNT = 60;
        const long BYTES = WIDTH * HEIGHT * 4L;
        using var a = Solid(WIDTH, HEIGHT, SKColors.Red);
        using var b = Solid(WIDTH, HEIGHT, SKColors.Red);
        using var pass = new RuntimeEffectPass(SOURCE, backend: ShaderBackend.Gpu);
        using var bitmap = new SKBitmap(WIDTH, HEIGHT);
        using var canvas = new SKCanvas(bitmap);
        foreach (var alternate in new[] { true, false })
        {
            pass.Draw(canvas, new(WIDTH, HEIGHT), new(0, new(60)), 0, a);
            var samples = new double[COUNT];
            var stats = new ShaderTransfers();
            for (var i = 0; i < COUNT; ++i)
            {
                var input = alternate && i % 2 == 0 ? b : a;
                var start = Stopwatch.GetTimestamp();
                pass.Draw(canvas, new(WIDTH, HEIGHT), new(i, new(60)), i % 2, input, transfers: stats);
                samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Assert.Equal(i % 2 == 0 ? SKColors.Red : SKColors.Yellow, bitmap.GetPixel(WIDTH / 2, HEIGHT / 2));
            }
            Assert.Equal(alternate ? BYTES * COUNT : 0, stats.UploadedBytes);
            Assert.Equal(alternate ? 0 : BYTES * COUNT, stats.ReusedBytes);
            Assert.Equal(BYTES * COUNT, stats.ReadbackBytes);
            Array.Sort(samples);
            output.WriteLine($"Alternating={alternate}, median={(samples[29] + samples[30]) / 2:F3} ms, p95={samples[56]:F3} ms, " +
                $"mean upload preparation={stats.UploadPreparation.TotalMilliseconds / COUNT:F3} ms, " +
                $"mean fence wait={stats.FenceWait.TotalMilliseconds / COUNT:F3} ms.");
        }
    }

    private static SKImage Solid(int width, int height, SKColor color)
    {
        using var bitmap = new SKBitmap(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        bitmap.Erase(color);
        bitmap.SetImmutable();
        return SKImage.FromBitmap(bitmap);
    }
}
