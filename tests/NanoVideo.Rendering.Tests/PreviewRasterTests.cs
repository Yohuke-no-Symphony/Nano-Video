using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class PreviewRasterTests
{
    [Fact]
    public void SoftwareAndAutomaticShadersScaleToTheWholeCanvasAndReturnToTheSameFullFrame()
    {
        const string SOURCE = """
            float2 resolution;
            float time;
            float4 PSMain(float4 position : SV_Position) : SV_Target
            {
                return float4(position.xy / resolution, time, 1);
            }
            """;
        var logical = new SKSizeI(127, 63);
        var quarter = new SKSizeI(32, 16);
        using var cpu = new RuntimeEffectPass(SOURCE, backend: ShaderBackend.Cpu);
        using var automatic = new RuntimeEffectPass(SOURCE);
        var original = Draw(automatic, logical);
        var low = Draw(automatic, quarter);
        var fallback = Draw(cpu, quarter);
        Assert.Equal(ShaderBackend.Cpu, cpu.Backend);
        Assert.Equal(logical.Width * logical.Height, low.Length);
        Assert.True(low[^1].Red > 240 && low[^1].Green > 240);
        // Allow the Vulkan implementations to differ by one level when quantizing floats to 8-bit channels.
        for (var i = 0; i < low.Length; i++)
        {
            Assert.InRange(Math.Abs((int)low[i].Red - fallback[i].Red), 0, 1);
            Assert.InRange(Math.Abs((int)low[i].Green - fallback[i].Green), 0, 1);
            Assert.InRange(Math.Abs((int)low[i].Blue - fallback[i].Blue), 0, 1);
            Assert.Equal(255, low[i].Alpha);
        }
        Assert.Equal(original, Draw(automatic, logical));

        SKColor[] Draw(RuntimeEffectPass pass, SKSizeI size)
        {
            using var pixels = new SKBitmap(logical.Width, logical.Height);
            using var canvas = new SKCanvas(pixels);
            pass.Draw(canvas, size, new(15, new(60)), 1, destination: logical);
            return pixels.Pixels;
        }
    }
}
