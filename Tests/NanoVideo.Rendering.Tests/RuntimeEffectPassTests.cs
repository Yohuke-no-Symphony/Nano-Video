using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class RuntimeEffectPassTests
{
    [Fact]
    public void ConvertedVideoInputsRefreshEveryFrameAndRemainIndependentAcrossSlots() =>
        CheckVideoInputs(ShaderBackend.Cpu);

    [MetalFact]
    public void MoltenVkRefreshesConvertedVideoInputsAcrossSlots() => CheckVideoInputs(ShaderBackend.Gpu);

    private static void CheckVideoInputs(ShaderBackend backend)
    {
        const string SOURCE = """
            Texture2D<float4> inputLayer;
            Texture2D<float4> inputLayerB;
            float4 PSMain(float4 p : SV_Position) : SV_Target {
                float4 a = inputLayer.Load(int3(p.xy, 0));
                float4 b = inputLayerB.Load(int3(p.xy, 0));
                return float4(a.r, b.g, a.b, 1);
            }
            """;
        using var pass = new RuntimeEffectPass(SOURCE, backend: backend);
        using var output = new SKBitmap(2, 2);
        using var canvas = new SKCanvas(output);
        using var second = new SKBitmap(2, 2, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        second.Erase(SKColors.Lime);
        using var other = SKImage.FromBitmap(second);
        void Check(int index, SKColor color, SKColor expected, int width = 2, bool direct = false)
        {
            using var bitmap = direct ? new SKBitmap(width, 2, SKColorType.Rgba8888, SKAlphaType.Premul)
                : new SKBitmap(width, 2, SKColorType.Bgra8888, SKAlphaType.Unpremul);
            bitmap.Erase(color);
            using var input = SKImage.FromBitmap(bitmap);
            pass.Draw(canvas, new(2, 2), new(index, new(60)), 0, input, inputB: other);
            Assert.All(output.Pixels, pixel => Assert.Equal(expected, pixel));
        }
        Check(0, SKColors.Red, SKColors.Yellow);
        Assert.Equal(0, pass.LastMappedInputBytes);
        Check(1, SKColors.Blue, SKColors.Cyan);
        Assert.Equal(32, pass.LastMappedInputBytes);
        Check(2, new(255, 0, 0, 128), new(128, 255, 0));
        Assert.Equal(32, pass.LastMappedInputBytes);
        Check(3, SKColors.Blue, SKColors.Cyan, 4);
        Assert.Equal(16, pass.LastMappedInputBytes);
        Check(4, SKColors.Black, SKColors.Lime, 4);
        Assert.Equal(48, pass.LastMappedInputBytes);
        Check(5, SKColors.Red, SKColors.Yellow, direct: true);
        Assert.Equal(16, pass.LastMappedInputBytes);
        pass.Draw(canvas, new(2, 2), new(6, new(60)), 0, inputB: other);
        Assert.Equal(16, pass.LastMappedInputBytes);
        Assert.All(output.Pixels, pixel => Assert.Equal(SKColors.Lime, pixel));
    }

    [Fact]
    public void BindsOnlyCustomFloat2UniformsAndResetsMissingValues()
    {
        const string SOURCE = """
            float2 resolution;
            float2 anchor;
            // float2 fake;
            /* float2 fake; */ float2 offset;
            float2 size;
            float4 PSMain(float4 position : SV_Position) : SV_Target {
                float2 p = position.xy;
                return float4(offset.x + size.y, offset.y, anchor.x / resolution.y, 1);
            }
            """;
        using var pass = new RuntimeEffectPass(SOURCE);
        Assert.Equal(["offset", "size"], pass.VectorUniforms);
        using var bitmap = new SKBitmap(1, 1);
        using var canvas = new SKCanvas(bitmap);
        pass.Draw(canvas, new(1, 1), new(0, new(60)), 1, vectors: new Dictionary<string, NanoVideo.Core.Projects.Vector2>
        {
            ["offset"] = new(.25, .75),
            ["size"] = new(0, .25),
            ["anchor"] = new(0, 0)
        });
        Assert.Equal(new SKColor(128, 191, 128), bitmap.GetPixel(0, 0));
        pass.Draw(canvas, new(1, 1), new(1, new(60)), 1);
        Assert.Equal(new SKColor(0, 0, 128), bitmap.GetPixel(0, 0));
    }

    [Theory]
    [InlineData("float2 energy;", "energy")]
    [InlineData("float2 series;", "series")]
    [InlineData("float2 inputLayer;", "inputLayer")]
    [InlineData("float2 offsets[2];", "offsets[1]")]
    public void RejectsReservedAndUnsupportedVectorNames(string declaration, string expression)
    {
        Assert.Throws<ArgumentException>("source", () => new RuntimeEffectPass(declaration +
            $" float4 PSMain() : SV_Target {{ return float4({expression}, 0, 1); }}"));
    }

    [Fact]
    public void BindsSpectrumMotionAndTintIndependentlyOfEnergy()
    {
        const string SOURCE = """
            Texture2D<float4> spectrum;
            float bandCount;
            float motion;
            float4 tint;
            float energy;
            float4 PSMain(float4 position : SV_Position) : SV_Target {
                float2 p = position.xy;
                return float4(tint.r, spectrum.Load(int3(max(0, (int)bandCount - 1), 0, 0)).r, motion * energy, 1);
            }
            """;
        using var pass = new RuntimeEffectPass(SOURCE);
        using var bitmap = new SKBitmap(1, 1);
        using var canvas = new SKCanvas(bitmap);
        pass.Draw(canvas, new(1, 1), new(0, new(60)), .5f, motion: .5f, tint: 0xFF800010, bands: [0, 1]);
        Assert.Equal(new SKColor(128, 255, 64), bitmap.GetPixel(0, 0));
        pass.Draw(canvas, new(1, 1), new(1, new(60)), .5f);
        Assert.Equal(new SKColor(255, 0, 128), bitmap.GetPixel(0, 0));
    }

    [Fact]
    public void BindsFrameAndInputLayerWithoutRetainingThePreviousFrame()
    {
        const string SOURCE = """
            Texture2D<float4> inputLayer;
            float2 resolution;
            float energy;
            float time;
            float4 PSMain(float4 position : SV_Position) : SV_Target {
                float2 p = position.xy;
                float4 src = inputLayer.Load(int3(p, 0));
                return float4(src.r, energy, time * resolution.y, 1);
            }
            """;
        using var input = new SKBitmap(2, 2);
        input.SetPixel(1, 0, SKColors.Red);
        using var image = SKImage.FromBitmap(input);
        using var output = new SKBitmap(2, 2);
        using var canvas = new SKCanvas(output);
        using var pass = new RuntimeEffectPass(SOURCE);
        pass.Draw(canvas, new(2, 2), new(15, new(60)), 1, image);
        Assert.Equal(new SKColor(255, 255, 128), output.GetPixel(1, 0));
        Assert.Equal(new SKColor(0, 255, 128), output.GetPixel(0, 0));
        pass.Draw(canvas, new(2, 2), new(0, new(60)), 0);
        Assert.Equal(SKColors.Black, output.GetPixel(1, 0));
    }

    [Fact]
    public void IncludesCompilerDiagnosticForInvalidSource()
    {
        var error = Assert.Throws<ArgumentException>("source",
            () => new RuntimeEffectPass("float4 PSMain(float4 position : SV_Position) : SV_Target { float2 p = position.xy; return undeclared; }"));
        Assert.Contains("undeclared", error.Message);
    }

    [Fact]
    public void ReflectsCustomScalarsAndIgnoresCommentedDeclarations()
    {
        using var pass = new RuntimeEffectPass("/* float2 speed; */ float speed; float4 PSMain() : SV_Target { return speed; }");
        Assert.Empty(pass.VectorUniforms);
        Assert.Equal("float", pass.Uniforms["speed"]);
    }
}
