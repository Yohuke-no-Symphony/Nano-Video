using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class HlslResourceTests
{
    [Theory]
    [InlineData("Texture2D<uint4> tex; float4 PSMain() : SV_Target { return tex.Load(int3(0, 0, 0)); }")]
    [InlineData("float4 PSMain(float3 uv : TEXCOORD0) : SV_Target { return float4(uv, 1); }")]
    [InlineData("float4 PSMain() : SV_Target1 { return 1; }")]
    [InlineData("float4 VSMain(float4 p : POSITION) : SV_Position { return p; } float4 PSMain() : SV_Target { return 1; }")]
    [InlineData("RWStructuredBuffer<float> data; float4 PSMain() : SV_Target { data[0] = 1; return 1; }")]
    [InlineData("RWTexture2D<float4> outputLayer; [numthreads(1,1,2)] void CSMain() { outputLayer[uint2(0, 0)] = 1; }")]
    public void RejectsIncompatibleShaderInterfacesBeforeCreatingPipeline(string source)
    {
        Assert.Throws<ArgumentException>("source", () => new RuntimeEffectPass(source));
    }

    [Fact]
    public void RejectsDisposedTexturesAndInvalidBufferLengthsBeforeRendering()
    {
        const string SOURCE = """
            StructuredBuffer<float2> points;
            Texture2D<float4> image;
            float4 PSMain() : SV_Target
            {
                return image.Load(int3(points[0], 0));
            }
            """;
        using var pass = new RuntimeEffectPass(SOURCE);
        using var output = new SKBitmap(1, 1);
        using var canvas = new SKCanvas(output);
        Assert.Throws<ArgumentException>("values", () => pass.Draw(canvas, new(1, 1), new(0, new(60)), 1,
            values: new Dictionary<string, float[]> { ["points"] = [1, 2, 3] }));
        var image = SKImage.FromBitmap(output);
        image.Dispose();
        Assert.Throws<ObjectDisposedException>(() => pass.Draw(canvas, new(1, 1), new(0, new(60)), 1,
            values: new Dictionary<string, float[]> { ["points"] = [0, 0] },
            textures: new Dictionary<string, SKImage> { ["image"] = image }));
    }

    [Fact]
    public void AutoSelectsWorkingBackendAndReportsFallback()
    {
        using var pass = new RuntimeEffectPass("float4 PSMain() : SV_Target { return float4(0, 1, 0, 1); }");
        using var bitmap = new SKBitmap(2, 2);
        using var canvas = new SKCanvas(bitmap);
        pass.Draw(canvas, new(2, 2), new(0, new(60)), 1);
        Assert.Equal(SKColors.Lime, bitmap.GetPixel(0, 0));
        Assert.NotEqual(ShaderBackend.Auto, pass.Backend);
        Assert.Equal(pass.Backend == ShaderBackend.Cpu, !string.IsNullOrEmpty(pass.FallbackReason));
        if (OperatingSystem.IsMacOS() && !File.Exists(Path.Combine(AppContext.BaseDirectory, "libMoltenVK.dylib")))
        {
            Assert.Equal(ShaderBackend.Cpu, pass.Backend);
        }
    }

    [Fact]
    public void MaterialBindsFloatPairsInVertexShaderAndHonorsOverrides()
    {
        const string SOURCE = """
            StructuredBuffer<float2> offsets;
            float4 VSMain(uint id : SV_VertexID) : SV_Position
            {
                float2 uv = float2((id << 1) & 2, id & 2);
                return float4(uv * float2(2, -2) + float2(-1, 1) + offsets[id], 0, 1);
            }
            float4 PSMain() : SV_Target { return float4(0, 1, 0, 1); }
            """;
        var asset = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Values = new() { ["offsets"] = [0, 0, 0, 0, 0, 0] }
        };
        using var material = new MaterialProgram(asset, _ => SOURCE, ShaderBackend.Cpu);
        using var bitmap = new SKBitmap(4, 2);
        using var canvas = new SKCanvas(bitmap);
        var images = new Dictionary<string, SKImage>();
        var values = new Dictionary<string, float[]>();
        material.Draw(canvas, new(4, 2), new(0, new(60)), null, null, values, images);
        Assert.All(bitmap.Pixels, pixel => Assert.Equal(SKColors.Lime, pixel));
        bitmap.Erase(SKColors.Blue);
        values["offsets"] = [1, 0, 1, 0, 1, 0];
        material.Draw(canvas, new(4, 2), new(1, new(60)), null, null, values, images);
        Assert.Equal(SKColors.Blue, bitmap.GetPixel(0, 0));
        Assert.Equal(SKColors.Lime, bitmap.GetPixel(3, 0));
    }

    [Fact]
    public void SwiftShaderBindsStructuredBufferToComputeAndGraphics()
    {
        CheckBuffers(ShaderBackend.Cpu);
    }

    [MetalFact]
    public void MoltenVkBindsStructuredBufferToComputeAndGraphics()
    {
        CheckBuffers(ShaderBackend.Gpu);
    }

    private static void CheckBuffers(ShaderBackend backend)
    {
        const string SOURCE = """
            StructuredBuffer<float3> palette;
            StructuredBuffer<float> opacity;
            float4 readColor(uint x)
            {
                uint count, stride;
                palette.GetDimensions(count, stride);
                return float4(palette[min(x, count - 1)], opacity[0]);
            }
            float4 PSMain(float4 position : SV_Position) : SV_Target
            {
                return readColor((uint)position.x);
            }
            RWTexture2D<float4> outputLayer;
            [numthreads(1,1,1)]
            void CSMain(uint3 id : SV_DispatchThreadID)
            {
                outputLayer[id.xy] = readColor(id.x);
            }
            """;
        using var bitmap = new SKBitmap(2, 1);
        using var canvas = new SKCanvas(bitmap);
        foreach (var entry in new[] { null, "CSMain" })
        {
            using var pass = new RuntimeEffectPass(SOURCE, computeEntry: entry, backend: backend);
            Assert.Equal("StructuredBuffer<float3>", pass.Uniforms["palette"]);
            var values = new Dictionary<string, float[]> { ["palette"] = [1, 0, 0, 0, 1, 0], ["opacity"] = [1] };
            pass.Draw(canvas, new(2, 1), new(0, new(60)), 1, values: values);
            Assert.Equal(SKColors.Red, bitmap.GetPixel(0, 0));
            Assert.Equal(SKColors.Lime, bitmap.GetPixel(1, 0));
            values["palette"] = [0, 0, 1];
            pass.Draw(canvas, new(2, 1), new(1, new(60)), 1, values: values);
            Assert.All(bitmap.Pixels, pixel => Assert.Equal(SKColors.Blue, pixel));
        }
    }
}
