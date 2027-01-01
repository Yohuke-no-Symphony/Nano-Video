using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class HlslIntermediateTests
{
    [Fact]
    public void RecordedImageSurvivesSubsequentWritesResizeAndRendererDisposal()
    {
        const string SOURCE = """
            float time;
            float4 PSMain(float4 p : SV_Position) : SV_Target
            {
                return time == 0 ? float4(1, 0, 0, 1) : float4(0, 0, 1, 1);
            }
            """;
        using var recorder = new SKPictureRecorder();
        using var result = new SKBitmap(8, 8);
        using var canvas = new SKCanvas(result);
        using (var pass = new RuntimeEffectPass(SOURCE, backend: ShaderBackend.Cpu))
        {
            var target = recorder.BeginRecording(SKRect.Create(8, 8));
            pass.Draw(target, new(8, 8), new(0, new(60)), 0);
            pass.Draw(canvas, new(8, 8), new(1, new(60)), 0);
            pass.Draw(canvas, new(4, 4), new(2, new(60)), 0);
            Assert.Equal(SKColors.Blue, result.GetPixel(2, 2));
        }
        using var picture = recorder.EndRecording();
        canvas.DrawPicture(picture);
        Assert.Equal(SKColors.Red, result.GetPixel(2, 2));
        Assert.Equal(SKColors.Red, result.GetPixel(6, 6));
    }

    [Fact]
    public void SwiftShaderPreservesFloatPixelTargetThroughSkia()
    {
        CheckIntermediate(ShaderBackend.Cpu);
    }

    [MetalFact]
    public void MoltenVkPreservesFloatPixelTargetThroughSkia()
    {
        CheckIntermediate(ShaderBackend.Gpu);
    }

    [Fact]
    public void ComputeDoesNotLeakUnwrittenPixelsFromPreviousFrame()
    {
        const string SOURCE = """
            float time;
            RWTexture2D<float4> outputLayer;
            [numthreads(1,1,1)]
            void CSMain(uint3 id : SV_DispatchThreadID)
            {
                if (time == 0 || id.x > 0) outputLayer[id.xy] = float4(1, 0, 0, 1);
            }
            """;
        using var pass = new RuntimeEffectPass(SOURCE, backend: ShaderBackend.Cpu);
        using var result = new SKBitmap(2, 1);
        using var canvas = new SKCanvas(result);
        pass.Draw(canvas, new(2, 1), new(0, new(60)), 0);
        Assert.Equal(SKColors.Red, result.GetPixel(0, 0));
        canvas.Clear(SKColors.Blue);
        pass.Draw(canvas, new(2, 1), new(1, new(60)), 0);
        Assert.Equal(SKColors.Blue, result.GetPixel(0, 0));
        Assert.Equal(SKColors.Red, result.GetPixel(1, 0));
    }

    [Fact]
    public void MaterialKeepsScaledIntermediatePrecisionWhenKeywordDisablesTheLastPass()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var asset = new MaterialAsset(Guid.NewGuid(), first)
        {
            Passes = [new(first) { Scale = .5 }, new(second), new(first) { EnabledBy = "EXTRA" }]
        };
        using var program = new MaterialProgram(asset, id => id == first
            ? "float4 PSMain() : SV_Target { return float4(-.25, 8192.5, .125, 1); }"
            : """
              Texture2D<float4> inputLayer;
              float4 PSMain(float4 position : SV_Position) : SV_Target
              {
                  float3 v = inputLayer.Load(int3(position.xy / 2, 0)).rgb;
                  return float4(v.x == -.25, v.y == 8192.5, v.z == .125, 1);
              }
              """);
        using var bitmap = new SKBitmap(6, 4);
        using var canvas = new SKCanvas(bitmap);
        program.Draw(canvas, new(6, 4), new(0, new(60)), null, null,
            new Dictionary<string, float[]>(), new Dictionary<string, SKImage>());
        Assert.All(bitmap.Pixels, pixel => Assert.Equal(SKColors.White, pixel));
    }

    private static void CheckIntermediate(ShaderBackend backend)
    {
        const string FIRST = """
            float4 PSMain() : SV_Target
            {
                return float4(-0.25, 174000.25, 0.125, 1);
            }
            """;
        const string SECOND = """
            Texture2D<float4> inputLayer;
            float4 PSMain(float4 position : SV_Position) : SV_Target
            {
                float3 v = inputLayer.Load(int3(position.xy, 0)).rgb;
                return float4(v.x == -0.25, v.y == 174000.25, v.z == 0.125, 1);
            }
            """;
        using var first = new RuntimeEffectPass(FIRST, backend: backend, highPrecision: true);
        using var second = new RuntimeEffectPass(SECOND, backend: backend);
        using var surface = SKSurface.Create(new SKImageInfo(3, 2, SKColorType.RgbaF32, SKAlphaType.Premul));
        first.Draw(surface.Canvas, new(3, 2), new(0, new(60)), 1);
        using var intermediate = surface.Snapshot();
        using var bitmap = new SKBitmap(3, 2);
        using var canvas = new SKCanvas(bitmap);
        second.Draw(canvas, new(3, 2), new(0, new(60)), 1, intermediate);
        Assert.All(bitmap.Pixels, pixel => Assert.Equal(SKColors.White, pixel));
    }
}
