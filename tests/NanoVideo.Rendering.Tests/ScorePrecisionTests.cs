using System.Runtime.InteropServices;
using SkiaSharp;
using NanoVideo.Core.Frames;
using Xunit.Abstractions;

namespace NanoVideo.Rendering.Tests;

public sealed class ScorePrecisionTests(ITestOutputHelper output)
{
    private const string RAW = """
        Texture2D<float4> score;
        float4 entryAt(float2 p) {
            return score.Load(int3(p + 0.25, 0));
        }
        """;

    // Each RGBA8 texel holds one little-endian signed fixed-point number. Only the probe's control uses this encoding.
    private const string PACKED = """
        Texture2D<float4> score;
        float valueAt(float2 p) {
            float4 b = floor(float4(score.Load(int3(p, 0))) * 255 + 0.5);
            float high = b.w >= 128 ? b.w - 256 : b.w;
            return ((high * 256 + b.z) * 256 + b.y) + b.x / 256;
        }
        float4 entryAt(float2 p) {
            float2 addr = float2(floor(p.x) * 4 + 0.75, p.y + 0.25);
            return float4(valueAt(addr), valueAt(addr + float2(1,0)),
                          valueAt(addr + float2(2,0)), valueAt(addr + float2(3,0)));
        }
        """;

    private const string VERIFY = """
        float4 PSMain(float4 position : SV_Position) : SV_Target {
            float2 p = position.xy;
            float4 entry = entryAt(p);
            float index = floor(p.x) + floor(p.y) * 2;
            float4 expected = float4(174000.25 + index, 174005.75 + index, -0.5 + index, 0.125 + index / 8);
            float4 diff = abs(entry - expected);
            return float4(diff.r == 0 ? 1 : 0, diff.g == 0 ? 1 : 0,
                         diff.b == 0 && diff.a == 0 ? 1 : 0, 1);
        }
        """;

    [Fact]
    public void CpuReadsRawAndPackedTexture()
    {
        Assert.True(CheckTexture(null, false));
        Assert.True(CheckTexture(null, true));
    }

    [Fact]
    public void CpuMatchesGeometryAtHitAndDuringScroll()
    {
        CheckMotion(null);
    }

    [MetalFact]
    public void MetalPreservesRawAndPackedValues()
    {
        MetalTestContext.Run((context, name) =>
        {
            output.WriteLine(name);
            Assert.True(CheckTexture(context, false));
            Assert.True(CheckTexture(context, true));
        });
    }

    [MetalFact]
    public void MetalMatchesGeometryAtHitAndDuringScroll()
    {
        MetalTestContext.Run((context, name) =>
        {
            output.WriteLine(name);
            CheckMotion(context);
        });
    }

    private static SKSurface NewSurface(GRContext? context, int width, int height)
    {
        using var colorSpace = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, colorSpace);
        var surface = context == null
            ? SKSurface.Create(info)
            : SKSurface.Create((GRRecordingContext)context, false, info);
        Assert.NotNull(surface);
        Assert.Equal(context?.Backend, surface.Context?.Backend);
        return surface;
    }

    private bool CheckTexture(GRContext? context, bool packed)
    {
        using var surface = NewSurface(context, 2, 2);
        ReadOnlySpan<float> values = [
            174000.25f, 174005.75f, -0.5f, 0.125f,
            174001.25f, 174006.75f, 0.5f, 0.25f,
            174002.25f, 174007.75f, 1.5f, 0.375f,
            174003.25f, 174008.75f, 2.5f, 0.5f
        ];
        var info = packed
            ? new SKImageInfo(8, 2, SKColorType.Rgba8888, SKAlphaType.Unpremul)
            : new SKImageInfo(2, 2, SKColorType.RgbaF32, SKAlphaType.Unpremul);
        var encoded = values.ToArray().Select(value => (int)(value * 256)).ToArray();
        using var texture = SKImage.FromPixelCopy(info, packed
            ? MemoryMarshal.AsBytes(encoded.AsSpan())
            : MemoryMarshal.AsBytes(values));
        using var pass = new RuntimeEffectPass((packed ? PACKED : RAW) + VERIFY,
            backend: context is null ? ShaderBackend.Cpu : ShaderBackend.Gpu);
        pass.Draw(surface.Canvas, new(2, 2), new(0, new(60)), 0, score: texture);
        using var pixels = new SKBitmap(2, 2);
        Assert.True(surface.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 0));
        output.WriteLine($"{info.ColorType}: {string.Join(", ", pixels.Pixels.Select(p => p.ToString()))}");
        return pixels.Pixels.All(color => color == SKColors.White);
    }

    private void CheckMotion(GRContext? context)
    {
        using var surface = NewSurface(context, 1920, 1080);
        using var pixels = new SKBitmap(1920, 1);
        var previous = 0;
        foreach (var index in new[] { 2388, 2400, 2412, 2399, 2400 })
        {
            var frame = new FrameContext(index, new(60));
            ScoreProbe.DrawGeometry(surface.Canvas, frame);
            Assert.True(surface.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 808));
            var geometry = pixels.Pixels;
            ScoreProbe.Draw(surface.Canvas, frame, context is null ? ShaderBackend.Cpu : ShaderBackend.Gpu);
            Assert.True(surface.ReadPixels(pixels.Info, pixels.GetPixels(), pixels.RowBytes, 0, 808));
            var shader = pixels.Pixels;
            var color = new SKColor(index < 2400 ? 0xff00dcff : 0xffffe040);
            var x = Array.IndexOf(shader, color);
            var width = Array.LastIndexOf(shader, color) - x + 1;
            output.WriteLine($"frame={index} x={x} width={width} color={color}");
            Assert.Equal(960 + (2400 - index) * 5, x);
            Assert.Equal(300, width);
            Assert.Equal(Array.IndexOf(geometry, color), x);
            Assert.Equal(Array.LastIndexOf(geometry, color), x + width - 1);
            Assert.True(shader[x + width + 2].Green > geometry[x + width + 2].Green);
            if (index == 2412)
            {
                Assert.InRange(previous - x, 59, 61);
            }
            previous = x;
        }
    }
}
