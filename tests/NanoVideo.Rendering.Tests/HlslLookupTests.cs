using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class HlslLookupTests
{
    [Theory]
    [InlineData("pointBorder", "Point Clamp")]
    [InlineData("NearestMirror", "Point Mirror")]
    [InlineData("LinearWrap", "Linear Repeat")]
    [InlineData("state", "Linear Clamp")]
    [InlineData("linear_mirror", "Linear Mirror")]
    [InlineData("Point Repeat", "Point Repeat")]
    public void DisplayedSamplerMatchesTheShaderDefault(string name, string mode)
    {
        Assert.Equal(mode, RuntimeEffectPass.SamplerMode(name));
        Assert.Equal(mode, RuntimeEffectPass.SamplerMode(mode));
    }

    [Fact]
    public void DynamicDrawTablesCanChangeInPlaceRecoverFromAnInvalidEditAndReturnToShared()
    {
        var shared = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Curves = new() { ["curve"] = [new(0, 1), new(1, 1)] },
            Gradients = new() { ["palette"] = [0xFF000000, 0xFF000000] }
        };
        using var program = new MaterialProgram(shared, _ => """
            // @curve "Mix"
            Texture2D<float4> curve;
            // @gradient "Color"
            Texture2D<float4> palette;
            float4 PSMain() : SV_Target
            {
                float3 color = palette.Load(int3(0, 0, 0)).rgb;
                return float4(color.r, curve.Load(int3(0, 0, 0)).x, color.b, 1);
            }
            """, ShaderBackend.Cpu);
        using var image = new SKBitmap(4, 4);
        using var canvas = new SKCanvas(image);
        SKColor Read(MaterialInstance? material)
        {
            canvas.Clear(SKColors.Transparent);
            program.Draw(canvas, new(4, 4), new(0, new(30)), null, null, new Dictionary<string, float[]>(),
                new Dictionary<string, SKImage>(), instance: material);
            return image.GetPixel(1, 1);
        }
        var local = new MaterialInstance(shared.Id);
        local.SetGradient("palette", 0xFFFF0000, 0xFF0000FF);
        local.SetCurve("curve", new Keyframe(0, 0), new Keyframe(1, 1));
        Assert.Equal(SKColors.Red, Read(local));
        Assert.Equal(SKColors.Lime, Read(null));
        local.Gradients!["palette"][0] = 0xFF0000FF;
        Assert.Equal(SKColors.Blue, Read(local));
        local.Curves!["curve"][0] = new(0, 1);
        Assert.Equal(SKColors.Cyan, Read(local));
        var invalid = local.Copy();
        invalid.SetGradient("palette", 0xFF000000);
        Assert.Throws<InvalidDataException>(() => Read(invalid));
        Assert.Equal(SKColors.Cyan, Read(local));
        local.Gradients = null;
        local.Curves = null;
        Assert.Equal(SKColors.Lime, Read(local));
    }
}
