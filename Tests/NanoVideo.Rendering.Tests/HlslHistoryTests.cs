using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering.Tests;

public sealed class HlslHistoryTests
{
    private const string UPDATE = """
        RWStructuredBuffer<float3> points;
        StructuredBuffer<float3> previous_points;
        uint elementCount;
        [numthreads(8,1,1)]
        void CSMain(uint3 id : SV_DispatchThreadID)
        {
            if (id.x >= elementCount) return;
            float3 prior = previous_points[id.x];
            points[id.x] += float3(0.125, prior.x, 0);
            points[id.x].z = id.x == elementCount - 1 ? 0.125 : 0;
        }
        """;
    private const string TRAIL = """
        StructuredBuffer<float3> points;
        RWTexture2D<float4> trail;
        Texture2D<float4> previous_trail;
        float2 resolution;
        [numthreads(4,4,1)]
        void CSMain(uint3 id : SV_DispatchThreadID)
        {
            if (any(id.xy >= (uint2)resolution)) return;
            uint width, stride;
            points.GetDimensions(width, stride);
            float3 p = points[width - 1];
            int2 q = int2(id.x == 0 ? 0 : id.x - 1, id.y);
            float last = previous_trail.Load(int3(q, 0)).x;
            trail[id.xy] = float4(last + p.z, p.x, p.y, 1);
        }
        """;
    private const string DISPLAY = """
        Texture2D<float4> trail;
        StructuredBuffer<float3> points;
        float4 PSMain(float4 p : SV_Position) : SV_Target
        {
            float4 result = trail.Load(int3(p.xy, 0));
            return result.y == points[0].x ? result : float4(1, 0, 0, 1);
        }
        """;

    [Fact]
    public void SwiftShaderReplaysIndependentBufferAndTextureHistory()
    {
        CheckHistory(ShaderBackend.Cpu);
        CheckBranches(ShaderBackend.Cpu);
    }

    [MetalFact]
    public void MoltenVkReplaysIndependentBufferAndTextureHistory()
    {
        CheckHistory(ShaderBackend.Gpu);
        CheckBranches(ShaderBackend.Gpu);
    }

    private static void CheckHistory(ShaderBackend backend)
    {
        var update = Guid.NewGuid();
        var trail = Guid.NewGuid();
        var display = Guid.NewGuid();
        var asset = new MaterialAsset(Guid.NewGuid(), display)
        {
            Passes = [new(update) { ElementCount = 19 }, new(trail), new(display)]
        };
        using var program = new MaterialProgram(asset, id => id == update ? UPDATE : id == trail ? TRAIL : DISPLAY, backend);
        Assert.True(program.UsesHistory);
        Assert.Empty(program.Properties);
        Assert.False(program.UsesTexture("trail"));
        using var bitmap = new SKBitmap(7, 3);
        using var canvas = new SKCanvas(bitmap);
        var values = new Dictionary<string, float[]>();
        var textures = new Dictionary<string, SKImage>();
        using var a = new ShaderHistory();
        using var b = new ShaderHistory();
        FrameContext At(int index) => new(index, new(30));

        void Check(ShaderHistory? history, int index, int step)
        {
            canvas.Clear(SKColors.Black);
            program.Draw(canvas, new(7, 3), At(index), null, null, values, textures, history: history);
            Assert.All(bitmap.Pixels, pixel =>
            {
                var expected = step * 255d / 8;
                Assert.InRange(Math.Abs(pixel.Red - expected), 0, 1);
                Assert.InRange(Math.Abs(pixel.Green - expected), 0, 1);
                Assert.InRange(Math.Abs(pixel.Blue - expected * (step - 1) / 2), 0, 1);
            });
        }

        Check(a, 4, 1);
        Check(a, 4, 1);
        Check(a, 5, 2);
        using var saved = a.Capture();
        Assert.Equal(5, saved.FrameIndex);
        Assert.True(saved.ByteCount >= (19 * 3 + 7 * 3 * 4) * sizeof(float) * 2);
        Check(b, 5, 1);
        Check(null, 5, 1);
        Check(null, 6, 1);
        program.Advance(new(7, 3), At(6), null, null, values, textures, a);
        Assert.Equal(6, a.FrameIndex);
        Check(a, 6, 3);
        Check(a, 7, 4);
        Assert.Throws<InvalidOperationException>(() => Check(a, 9, 5));
        Assert.Throws<InvalidOperationException>(() => Check(a, 5, 2));
        a.Restore(saved);
        Check(a, 5, 2);
        Check(a, 6, 3);
        Check(b, 6, 2);
        a.Reset();
        Assert.Null(a.FrameIndex);
        Check(a, 12, 1);
        b.Restore(saved);
        saved.Dispose();
        Check(b, 6, 3);
    }

    private static void CheckBranches(ShaderBackend backend)
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var asset = new MaterialAsset(Guid.NewGuid(), a)
        {
            Passes = [new(a) { Scale = .5 }, new(b), new(c) { Inputs = new() { ["branch"] = 0 } }]
        };
        using var program = new MaterialProgram(asset, id => id == a
            ? "float4 PSMain() : SV_Target { return float4(-2.5, 0, 0, 1); }"
            : id == b
                ? """
                  Texture2D<float4> inputLayer;
                  RWTexture2D<float4> outputLayer;
                  [numthreads(1,1,1)]
                  void CSMain(uint3 i : SV_DispatchThreadID)
                  {
                      outputLayer[i.xy] = inputLayer.Load(int3(i.xy / 2, 0)) * 2;
                  }
                  """
                : """
                  Texture2D<float4> inputLayer;
                  Texture2D<float4> branch;
                  float4 PSMain(float4 p : SV_Position) : SV_Target
                  {
                      return float4(inputLayer.Load(int3(p.xy,0)).x == -5, branch.Load(int3(p.xy / 2,0)).x == -2.5, 0, 1);
                  }
                  """, backend);
        Assert.False(program.UsesHistory);
        using var bitmap = new SKBitmap(6, 4);
        using var canvas = new SKCanvas(bitmap);
        program.Draw(canvas, new(6, 4), new(0, new(30)), null, null, new Dictionary<string, float[]>(),
            new Dictionary<string, SKImage>());
        Assert.All(bitmap.Pixels, pixel => Assert.Equal(SKColors.Yellow, pixel));
    }
}
