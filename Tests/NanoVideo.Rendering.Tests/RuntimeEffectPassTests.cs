using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class RuntimeEffectPassTests
{
    [Fact]
    public void BindsOnlyCustomFloat2UniformsAndResetsMissingValues()
    {
        const string SOURCE = """
            uniform float2 resolution;
            uniform float2 anchor;
            // uniform float2 fake;
            uniform /* float2 fake; */ float2 offset;
            uniform float2 size;
            half4 main(float2 p) {
                return half4(offset.x + size.y, offset.y, anchor.x / resolution.y, 1);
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
    [InlineData("/* uniform float2 speed; */ uniform float speed;")]
    [InlineData("uniform float2 energy;")]
    [InlineData("uniform float2 series;")]
    [InlineData("uniform float2 inputLayer;")]
    [InlineData("uniform float2 offsets[2];")]
    public void RejectsFakeReservedAndUnsupportedVectorNames(string declaration)
    {
        Assert.Throws<ArgumentException>("source", () => new RuntimeEffectPass(declaration +
            " half4 main(float2 p) { return half4(1); }"));
    }

    [Fact]
    public void BindsSpectrumMotionAndTintIndependentlyOfEnergy()
    {
        const string SOURCE = """
            uniform shader spectrum;
            uniform float bandCount;
            uniform float motion;
            uniform float4 tint;
            uniform float energy;
            half4 main(float2 p) {
                return half4(tint.r, spectrum.eval(float2(bandCount - .5, .5)).r, motion * energy, 1);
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
            uniform shader inputLayer;
            uniform float2 resolution;
            uniform float energy;
            uniform float time;
            half4 main(float2 p) {
                half4 src = inputLayer.eval(p);
                return half4(src.r, energy, time * resolution.y, 1);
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
            () => new RuntimeEffectPass("half4 main(float2 p) { return undeclared; }"));
        Assert.Contains("undeclared", error.Message);
    }

    [Fact]
    public void RejectsUnboundParameter()
    {
        var error = Assert.Throws<ArgumentException>("source",
            () => new RuntimeEffectPass("uniform float unknown; half4 main(float2 p) { return half4(unknown); }"));
        Assert.Contains("unknown", error.Message);
    }
}
