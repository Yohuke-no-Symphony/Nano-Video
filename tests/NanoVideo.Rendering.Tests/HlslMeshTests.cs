using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class HlslMeshTests
{
    [Fact]
    public void SwiftShaderDrawsIndexedGridAndDispatchesElements()
    {
        CheckGrid(ShaderBackend.Cpu);
        CheckInstances(ShaderBackend.Cpu);
        CheckDispatch(ShaderBackend.Cpu);
    }

    [MetalFact]
    public void MoltenVkDrawsIndexedGridAndDispatchesElements()
    {
        CheckGrid(ShaderBackend.Gpu);
        CheckInstances(ShaderBackend.Gpu);
        CheckDispatch(ShaderBackend.Gpu);
    }

    private static void CheckGrid(ShaderBackend backend)
    {
        const string SOURCE = """
            float4 VSMain(float2 p : POSITION, float2 uv : TEXCOORD0, out float2 v : TEXCOORD0) : SV_Position
            {
                v = uv;
                p.y -= 0.5 * (1 - abs(p.x));
                return float4(p, 0, 1);
            }
            float4 PSMain(float2 uv : TEXCOORD0) : SV_Target
            {
                return float4(uv.x < 0.5, uv.x >= 0.5, uv.y >= 0.5, 1);
            }
            """;
        using var bitmap = new SKBitmap(16, 16);
        using var canvas = new SKCanvas(bitmap);
        var id = Guid.NewGuid();
        foreach (var columns in new[] { 1, 2 })
        {
            var asset = new MaterialAsset(Guid.NewGuid(), id)
            {
                Passes = [new(id) { MeshColumns = columns, MeshRows = 3 }]
            };
            using var program = new MaterialProgram(asset, _ => SOURCE, backend);
            canvas.Clear(SKColors.Black);
            program.Draw(canvas, new(16, 16), new(0, new(30)), null, null,
                new Dictionary<string, float[]>(), new Dictionary<string, SKImage>());
            Assert.Equal(columns == 1 ? SKColors.Red : SKColors.Black, bitmap.GetPixel(7, 1));
            Assert.Equal(SKColors.Red, bitmap.GetPixel(0, 1));
            Assert.Equal(SKColors.Lime, bitmap.GetPixel(15, 1));
            Assert.Equal(SKColors.Cyan, bitmap.GetPixel(14, 14));
        }
    }

    private static void CheckInstances(ShaderBackend backend)
    {
        const string SOURCE = """
            StructuredBuffer<float2> centers;
            float4 VSMain(float2 p : POSITION, uint i : SV_InstanceID) : SV_Position
            {
                return float4(p * 0.5 + centers[i], 0, 1);
            }
            float4 PSMain() : SV_Target { return float4(0.5, 0, 0, 0.5); }
            """;
        using var pass = new RuntimeEffectPass(SOURCE, backend: backend, meshColumns: 1, meshRows: 1, blendInstances: true);
        using var bitmap = new SKBitmap(16, 4);
        using var canvas = new SKCanvas(bitmap);
        var values = new Dictionary<string, float[]> { ["centers"] = [-.25f, 0, .25f, 0] };
        canvas.Clear(SKColors.Black);
        pass.Draw(canvas, new(16, 4), new(0, new(30)), 1, values: values, instanceCount: 2);
        Assert.InRange(bitmap.GetPixel(3, 2).Red, 127, 128);
        Assert.InRange(bitmap.GetPixel(8, 2).Red, 190, 192);
        Assert.InRange(bitmap.GetPixel(12, 2).Red, 127, 128);
        canvas.Clear(SKColors.Black);
        pass.Draw(canvas, new(16, 4), new(1, new(30)), 1, values: values);
        Assert.Equal(SKColors.Black, bitmap.GetPixel(12, 2));
    }

    private static void CheckDispatch(ShaderBackend backend)
    {
        const string SOURCE = """
            uint elementCount;
            RWTexture2D<float4> outputLayer;
            [numthreads(8,1,1)]
            void CSMain(uint3 id : SV_DispatchThreadID)
            {
                if (id.x < elementCount)
                {
                    outputLayer[uint2(id.x % 7, id.x / 7)] = float4(0, 1, 0, 1);
                }
            }
            """;
        using var pass = new RuntimeEffectPass(SOURCE, backend: backend, elementCount: 19);
        using var bitmap = new SKBitmap(7, 3);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Black);
        pass.Draw(canvas, new(7, 3), new(0, new(30)), 1);
        Assert.All(bitmap.Pixels.Take(19), pixel => Assert.Equal(SKColors.Lime, pixel));
        Assert.All(bitmap.Pixels.Skip(19), pixel => Assert.Equal(SKColors.Black, pixel));
    }
}
