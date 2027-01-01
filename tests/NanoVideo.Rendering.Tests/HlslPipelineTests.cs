using NanoVideo.Graph;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class HlslPipelineTests
{
    [Fact]
    public void SwiftShaderRunsEveryBuiltInTransition()
    {
        Assert.Equal(30, TransitionPresets.All.Count);
        using var first = Solid(SKColors.Red);
        using var second = Solid(SKColors.Lime);
        using var output = new SKBitmap(7, 5);
        using var canvas = new SKCanvas(output);
        foreach (var preset in TransitionPresets.All)
        {
            var source = Assert.Single(preset.Graph.Nodes, n => n.Kind == "Shader").Source;
            using var pass = new RuntimeEffectPass(source, backend: ShaderBackend.Cpu);
            Assert.True(pass.UsesInput && pass.UsesInputB);
            pass.Draw(canvas, new(7, 5), new(0, new(60)), 1, first, inputB: second);
            Assert.All(output.Pixels, pixel => Assert.Equal(SKColors.Red, pixel));
            pass.Draw(canvas, new(7, 5), new(1, new(60)), 1, first, inputB: second, progress: .5f);
            pass.Draw(canvas, new(7, 5), new(2, new(60)), 1, first, inputB: second, progress: 1);
            Assert.All(output.Pixels, pixel => Assert.Equal(SKColors.Lime, pixel));
        }
    }

    [Fact]
    public void SwiftShaderRunsVertexPixelAndComputeTemplates()
    {
        CheckTemplates(ShaderBackend.Cpu);
    }

    [MetalFact]
    public void MoltenVkRunsVertexPixelAndComputeTemplates()
    {
        CheckTemplates(ShaderBackend.Gpu);
    }

    [Fact]
    public void CustomEntriesShareFrameConstantsAndBindIndependentTextureAndSampler()
    {
        const string SOURCE = """
            cbuffer Settings : register(b1) { float exposure; float2 offset; int channels; };
            Texture2D<float4> pattern : register(t0);
            SamplerState sampleMode : register(s0);

            float4 Vertex(uint id : SV_VertexID, out float2 uv : TEXCOORD0) : SV_Position
            {
                float2 p = float2((id << 1) & 2, id & 2);
                uv = p + offset;
                return float4(p * float2(2, -2) + float2(-1, 1), 0, 1);
            }

            float4 Pixel(float2 uv : TEXCOORD0) : SV_Target
            {
                float4 color = pattern.Sample(sampleMode, uv);
                return float4(color.rgb * exposure * channels, 1);
            }
            """;
        using var pass = new RuntimeEffectPass(SOURCE, "Pixel", "Vertex", backend: ShaderBackend.Cpu);
        Assert.Equal("Texture2D", pass.Uniforms["pattern"]);
        Assert.Equal("SamplerState", pass.Uniforms["sampleMode"]);
        Assert.Equal("int", pass.Uniforms["channels"]);
        using var source = new SKBitmap(2, 1);
        source.SetPixel(0, 0, SKColors.Red);
        source.SetPixel(1, 0, SKColors.Blue);
        using var image = SKImage.FromBitmap(source);
        using var bitmap = new SKBitmap(2, 1);
        using var canvas = new SKCanvas(bitmap);
        var textures = new Dictionary<string, SKImage> { ["pattern"] = image };
        var values = new Dictionary<string, float[]> { ["offset"] = [1, 0], ["exposure"] = [.25f], ["channels"] = [2] };
        pass.Draw(canvas, new(2, 1), new(0, new(60)), 1, values: values, textures: textures,
            samplers: new Dictionary<string, string> { ["sampleMode"] = "PointRepeat" });
        Assert.Equal(new SKColor(128, 0, 0), bitmap.GetPixel(0, 0));
        Assert.Equal(new SKColor(0, 0, 128), bitmap.GetPixel(1, 0));
        pass.Draw(canvas, new(2, 1), new(0, new(60)), 1, values: values, textures: textures);
        // Linear filtering can round an exact half down by one UNORM8 step.
        var clamped = bitmap.GetPixel(0, 0);
        Assert.Equal((byte)0, clamped.Red);
        Assert.InRange(clamped.Blue, (byte)127, (byte)128);
        pass.Draw(canvas, new(2, 1), new(0, new(60)), 1, values: values);
        Assert.Equal(SKColors.Black, bitmap.GetPixel(0, 0));
    }

    [Fact]
    public void ExplicitComputeEntryDispatchesPartialGroupsAndResizesBetweenFrames()
    {
        const string SOURCE = """
            float2 resolution;
            RWTexture2D<float4> outputLayer;

            [numthreads(4, 2, 1)]
            void Process(uint3 id : SV_DispatchThreadID)
            {
                if (any(id.xy >= uint2(resolution))) return;
                outputLayer[id.xy] = float4(float2(id.xy) / (resolution - 1), 0, 1);
            }

            float4 PSMain() : SV_Target { return float4(0, 0, 1, 1); }
            """;
        using var pass = new RuntimeEffectPass(SOURCE, computeEntry: "Process", backend: ShaderBackend.Cpu);
        Assert.True(pass.IsCompute);
        foreach (var size in new SKSizeI[] { new(9, 5), new(5, 3), new(12, 4) })
        {
            using var bitmap = new SKBitmap(size.Width, size.Height);
            using var canvas = new SKCanvas(bitmap);
            pass.Draw(canvas, size, new(0, new(60)), 1);
            Assert.Equal(SKColors.Black, bitmap.GetPixel(0, 0));
            Assert.Equal(SKColors.Yellow, bitmap.GetPixel(size.Width - 1, size.Height - 1));
        }
    }

    private static void CheckTemplates(ShaderBackend backend)
    {
        using var source = new SKBitmap(7, 5);
        source.Erase(SKColors.Black);
        source.SetPixel(0, 0, SKColors.Lime);
        source.SetPixel(6, 4, SKColors.Red);
        using var image = SKImage.FromBitmap(source);
        using var bitmap = new SKBitmap(7, 5);
        using var canvas = new SKCanvas(bitmap);
        foreach (var text in new[] { HlslTemplates.FILTER, HlslTemplates.TRANSITION,
                     HlslTemplates.VERTEX_PIXEL, HlslTemplates.COMPUTE })
        {
            using var pass = new RuntimeEffectPass(text, backend: backend);
            Assert.Equal(text == HlslTemplates.COMPUTE, pass.IsCompute);
            canvas.Clear(SKColors.Magenta);
            pass.Draw(canvas, new(7, 5), new(0, new(60)), 0, image);
            Assert.Equal(backend, pass.Backend);
            Assert.Equal(source.Pixels, bitmap.Pixels);
        }
    }

    private static SKImage Solid(SKColor color)
    {
        using var bitmap = new SKBitmap(7, 5);
        bitmap.Erase(color);
        return SKImage.FromBitmap(bitmap);
    }
}
