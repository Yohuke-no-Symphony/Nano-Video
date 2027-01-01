using System.Diagnostics;
using NanoVideo.Core.Projects;
using SkiaSharp;
using Xunit.Abstractions;

namespace NanoVideo.Rendering.Tests;

public sealed class ShaderTextureTests(ITestOutputHelper output)
{
    private static readonly SKImageInfo info = new(8, 4, SKColorType.Bgra8888, SKAlphaType.Premul);

    [GpuTextureFact]
    public void ImportedTexturesKeepChannelsOrientationAndSurviveReuse()
    {
        using var session = GpuRenderSession.TryCreate(1024 * 1024, out var reason);
        Assert.True(session is not null, reason);
        using var active = session.Activate();
        using var source = session.RenderImage(info, canvas =>
        {
            canvas.Clear(SKColors.Blue);
            using var paint = new SKPaint { Color = SKColors.Red };
            canvas.DrawRect(0, 0, info.Width, 2, paint);
        });
        var stats = new ShaderTransfers();
        const string PIXELS = """
            Texture2D<float4> inputLayer;
            Texture2D<float4> inputLayerB;
            float4 PSMain(float4 p : SV_Position) : SV_Target
            {
                float4 a = inputLayer.Load(int3(p.xy, 0));
                float4 b = inputLayerB.Load(int3(p.xy, 0));
                return float4(a.b, 0, b.r, 1);
            }
            """;
        using var pass = new RuntimeEffectPass(PIXELS, backend: ShaderBackend.Gpu);
        using var first = pass.RenderImage(info.Size, new(0, new(60)), 0, source, inputB: source, transfers: stats);
        Assert.NotNull(first);
        Assert.True(first.IsTextureBacked, stats.TextureFallbackReason);
        using var second = pass.RenderImage(info.Size, new(1, new(60)), 0, first, inputB: first, transfers: stats);
        Assert.NotNull(second);
        Assert.True(second.IsTextureBacked, stats.TextureFallbackReason);
        pass.Dispose();
        Assert.Equal(4L * info.BytesSize, stats.SharedInputBytes);
        Assert.Equal(2L * info.BytesSize, stats.SharedOutputBytes);
        Assert.Equal(0, stats.UploadedBytes);
        Assert.Equal(0, stats.ReadbackBytes);
        Assert.Null(stats.TextureFallbackReason);
        using var a = session.Run(() => SKBitmap.FromImage(first));
        using var b = session.Run(() => SKBitmap.FromImage(second));
        Assert.Equal(SKColors.Blue, a.GetPixel(1, 0));
        Assert.Equal(SKColors.Red, a.GetPixel(1, 3));
        Assert.Equal(SKColors.Red, b.GetPixel(1, 0));
        Assert.Equal(SKColors.Blue, b.GetPixel(1, 3));
    }

    [GpuTextureFact]
    public void OpaqueBgraInputsPreserveChannelsAndFeedbackWhenRedrawn()
    {
        var sample = Guid.NewGuid();
        var simulate = Guid.NewGuid();
        var display = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), display) { Passes = [new(sample), new(simulate), new(display)] };
        string Source(Guid pass) => pass == sample
            ? """
              Texture2D<float4> inputLayer;
              float4 PSMain(float4 p : SV_Position) : SV_Target
              {
                  return inputLayer.Load(int3(p.xy, 0));
              }
              """
            : pass == simulate
            ? """
              Texture2D<float4> inputLayer;
              Texture2D<float4> previous_trail;
              RWTexture2D<float4> trail;
              [numthreads(1,1,1)]
              void CSMain(uint3 id : SV_DispatchThreadID)
              {
                  trail[id.xy] = previous_trail.Load(int3(id.xy, 0)) + inputLayer.Load(int3(id.xy, 0)) * 0.25;
              }
              """
            : """
              Texture2D<float4> trail;
              float4 PSMain(float4 p : SV_Position) : SV_Target
              {
                  return float4(trail.Load(int3(p.xy,0)).rgb, 1);
              }
              """;
        using var session = GpuRenderSession.TryCreate(1024 * 1024, out var reason);
        Assert.True(session is not null, reason);
        using var active = session.Activate();
        using var frame = session.Render(info, canvas => canvas.Clear(new SKColor(240, 128, 32)));
        using var input = session.Import(frame.Texture, info.WithAlphaType(SKAlphaType.Opaque), frame.Retain().Dispose);
        Assert.NotNull(input);
        using var program = new MaterialProgram(material, Source, ShaderBackend.Gpu);
        using var history = new ShaderHistory();
        var values = new Dictionary<string, float[]>();
        var images = new Dictionary<string, SKImage>();
        var stats = new ShaderTransfers();
        program.Advance(info.Size, new(0, new(60)), input, null, values, images, history, transfers: stats);
        Assert.Equal(0, stats.SharedOutputBytes);
        foreach (var index in new[] { 1, 1, 2 })
        {
            using var texture = session.Render(info, canvas =>
                program.Draw(canvas, info.Size, new(index, new(60)), input, null, values, images, history: history, transfers: stats));
            using var result = session.Readback(texture);
            using var pixels = SKBitmap.FromImage(result);
            var steps = 1 + index;
            var expected = new SKColor((byte)(60 * steps), (byte)(32 * steps), (byte)(8 * steps));
            Assert.All(pixels.Pixels, color => Assert.Equal(expected, color));
        }
        Assert.Equal(4L * info.BytesSize, stats.SharedInputBytes);
        Assert.Equal(3L * info.BytesSize, stats.SharedOutputBytes);
        Assert.Equal(0, stats.UploadedBytes);
        Assert.Equal(0, stats.ReadbackBytes);
        Assert.Null(stats.TextureFallbackReason);

        // The same pixels labeled as straight alpha require conversion before sampling.
        using var straight = session.Import(frame.Texture, info.WithAlphaType(SKAlphaType.Unpremul), frame.Retain().Dispose);
        Assert.NotNull(straight);
        var converted = new ShaderTransfers();
        program.Advance(info.Size, new(3, new(60)), straight, null, values, images, history, transfers: converted);
        Assert.Equal(info.BytesSize, converted.ReadbackBytes);
        Assert.Equal(info.BytesSize, converted.UploadedBytes);
        Assert.Equal(0, converted.SharedInputBytes);
        Assert.NotNull(converted.TextureFallbackReason);
    }

    [GpuTextureFact]
    public void FloatTargetsPreserveOutOfRangeComponentsIncludingOnFallback()
    {
        using var session = GpuRenderSession.TryCreate(1024 * 1024, out var reason);
        Assert.True(session is not null, reason);
        using var active = session.Activate();
        using var first = new RuntimeEffectPass(
            "float4 PSMain() : SV_Target { return float4(-.25, 174000.25, .125, 1); }",
            backend: ShaderBackend.Gpu, highPrecision: true);
        using var second = new RuntimeEffectPass("""
            Texture2D<float4> inputLayer;
            float4 PSMain(float4 position : SV_Position) : SV_Target
            {
                float3 v = inputLayer.Load(int3(position.xy, 0)).rgb;
                return float4(v.x == -.25, v.y == 174000.25, v.z == .125, 1);
            }
            """, backend: ShaderBackend.Gpu);
        var stats = new ShaderTransfers();
        using var intermediate = first.RenderImage(info.Size, new(0, new(60)), 0, transfers: stats);
        Assert.NotNull(intermediate);
        Assert.Equal(SKColorType.RgbaF32, intermediate.ColorType);
        if (OperatingSystem.IsMacOS())
        {
            Assert.False(intermediate.IsTextureBacked);
        }
        using var final = second.RenderImage(info.Size, new(0, new(60)), 0, intermediate, transfers: stats);
        Assert.NotNull(final);
        using var pixels = session.Run(() => SKBitmap.FromImage(final));
        Assert.All(pixels.Pixels, pixel => Assert.Equal(SKColors.White, pixel));
        var floatBytes = 4L * info.BytesSize;
        if (intermediate.IsTextureBacked)
        {
            Assert.Equal(0, stats.UploadedBytes);
            Assert.Equal(0, stats.ReadbackBytes);
            Assert.Equal(floatBytes, stats.SharedInputBytes);
            Assert.Equal(floatBytes + info.BytesSize, stats.SharedOutputBytes);
            Assert.Null(stats.TextureFallbackReason);
        }
        else
        {
            Assert.Equal(floatBytes, stats.UploadedBytes);
            Assert.Equal(floatBytes, stats.ReadbackBytes);
            Assert.Equal(info.BytesSize, stats.SharedOutputBytes);
            Assert.NotNull(stats.TextureFallbackReason);
            output.WriteLine($"RGBA32F fallback: {stats.TextureFallbackReason}");
        }
    }

    [MetalFact]
    public void FourKFeedbackSeekReplaysEveryStepWithoutDrawingTheDisplayPass()
    {
        var size = new SKImageInfo(3840, 2160, SKColorType.Bgra8888, SKAlphaType.Premul);
        var simulate = Guid.NewGuid();
        var display = Guid.NewGuid();
        var material = new MaterialAsset(Guid.NewGuid(), display) { Passes = [new(simulate), new(display)] };
        string Source(Guid pass) => pass == simulate
            ? """
              RWTexture2D<float4> trail;
              Texture2D<float4> previous_trail;
              float2 resolution;
              float time;
              [numthreads(8,8,1)]
              void CSMain(uint3 id : SV_DispatchThreadID)
              {
                  if (any(id.xy >= (uint2)resolution)) return;
                  float4 last = previous_trail.Load(int3(id.xy, 0));
                  trail[id.xy] = float4(last.x + 1.0 / 256.0, time / 8.0, id.y / resolution.y, 1.0);
              }
              """
            : """
              Texture2D<float4> trail;
              float4 PSMain(float4 p : SV_Position) : SV_Target
              {
                  return trail.Load(int3(p.xy, 0));
              }
              """;
        using var session = GpuRenderSession.TryCreate(4L * size.BytesSize, out var reason);
        Assert.True(session is not null, reason);
        using var active = session.Activate();
        using var program = new MaterialProgram(material, Source);
        using var history = new ShaderHistory();
        var values = new Dictionary<string, float[]>();
        var images = new Dictionary<string, SKImage>();
        var stats = new ShaderTransfers();
        var checkpoints = new Queue<ShaderSnapshot>();
        try
        {
            for (var i = 0; i < 240; ++i)
            {
                program.Advance(size.Size, new(i, new(60)), null, null, values, images, history, transfers: stats);
                Assert.Equal(ShaderBackend.Gpu, history.Backend);
                if (i % 60 == 0 || i > 180 && i % 6 == 0)
                {
                    checkpoints.Enqueue(history.CaptureForNextFrame());
                    if (checkpoints.Count > 4)
                    {
                        checkpoints.Dequeue().Dispose();
                    }
                }
            }
            Assert.Equal(1, program.LastPassCount);
            Assert.Equal(0, stats.SharedOutputBytes);
            using var target = session.Render(size, canvas => program.Draw(canvas, size.Size,
                new(240, new(60)), null, null, values, images, history: history, transfers: stats));
            Assert.Equal(2, program.LastPassCount);
            Assert.Equal(size.BytesSize, stats.SharedOutputBytes);
            Assert.Equal(0, stats.ReadbackBytes);
            using var image = session.Readback(target);
            using var pixels = image.PeekPixels();
            Assert.Equal(new SKColor(240, 128, 0), pixels.GetPixelColor(0, 0));
            Assert.Equal(new SKColor(240, 128, 255), pixels.GetPixelColor(size.Width - 1, size.Height - 1));
        }
        finally
        {
            foreach (var snapshot in checkpoints)
            {
                snapshot.Dispose();
            }
        }
    }

    [GpuTextureFact]
    public void SoftwareShadersExplicitlyDownloadTextureInputs()
    {
        using var session = GpuRenderSession.TryCreate(1024 * 1024, out var reason);
        Assert.True(session is not null, reason);
        using var active = session.Activate();
        using var source = session.RenderImage(info, canvas => canvas.Clear(SKColors.Red));
        var stats = new ShaderTransfers();
        using var pass = new RuntimeEffectPass("""
            Texture2D<float4> inputLayer;
            float4 PSMain(float4 p : SV_Position) : SV_Target { return inputLayer.Load(int3(p.xy,0)); }
            """, backend: ShaderBackend.Cpu);
        using var final = pass.RenderImage(info.Size, new(0, new(60)), 0, source, transfers: stats);
        Assert.NotNull(final);
        Assert.False(final.IsTextureBacked);
        using var pixels = SKBitmap.FromImage(final);
        Assert.All(pixels.Pixels, pixel => Assert.Equal(SKColors.Red, pixel));
        Assert.Equal(info.BytesSize, stats.UploadedBytes);
        Assert.Equal(2L * info.BytesSize, stats.ReadbackBytes);
        Assert.NotNull(stats.TextureFallbackReason);
    }

    [GpuTextureFact]
    public void Compare4KMaterialToCompositorTransfers()
    {
        const int FRAMES = 20;
        var size = new SKImageInfo(3840, 2160, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var session = GpuRenderSession.TryCreate(4L * size.BytesSize, out var reason);
        Assert.True(session is not null, reason);
        using var pass = new RuntimeEffectPass("""
            float time;
            float4 PSMain(float4 p : SV_Position) : SV_Target
            {
                return float4(p.x / 3840.0, p.y / 2160.0, time, 1);
            }
            """, backend: ShaderBackend.Gpu);

        double[] raster = new double[FRAMES];
        double[] shared = new double[FRAMES];
        for (var i = -2; i < FRAMES; i++)
        {
            var frame = Math.Max(i, 0);
            using var reference = Render(false, frame, out var before);
            using var accelerated = Render(true, frame, out var after);
            if (i >= 0)
            {
                raster[i] = before;
                shared[i] = after;
            }
            if (i == FRAMES - 1)
            {
                using var expected = session.Readback(reference);
                using var actual = session.Readback(accelerated);
                using var left = expected.PeekPixels();
                using var right = actual.PeekPixels();
                Assert.True(left.GetPixelSpan().SequenceEqual(right.GetPixelSpan()));
            }
        }
        Array.Sort(raster);
        Array.Sort(shared);
        output.WriteLine($"4K shader and composition, {FRAMES} samples, CPU handoff median {Median(raster):F2} ms, " +
            $"GPU handoff median {Median(shared):F2} ms.");

        static double Median(double[] values) => (values[FRAMES / 2 - 1] + values[FRAMES / 2]) / 2;

        GpuTexture Render(bool share, int frame, out double ms)
        {
            using var scope = share ? session.Activate() : null;
            var stats = new ShaderTransfers();
            var start = Stopwatch.GetTimestamp();
            var result = session.Render(size, canvas => pass.Draw(canvas, size.Size, new(frame, new(60)), 0, transfers: stats));
            ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.Null(stats.TextureFallbackReason);
            Assert.Equal(share ? 0 : size.BytesSize, stats.ReadbackBytes);
            Assert.Equal(share ? size.BytesSize : 0, stats.SharedOutputBytes);
            return result;
        }
    }
}
