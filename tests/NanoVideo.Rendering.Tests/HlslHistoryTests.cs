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
        CheckCheckpointEviction(ShaderBackend.Cpu);
        CheckBranches(ShaderBackend.Cpu);
        CheckWarmupChain(ShaderBackend.Cpu);
    }

    [MetalFact]
    public void MoltenVkReplaysIndependentBufferAndTextureHistory()
    {
        CheckHistory(ShaderBackend.Gpu);
        CheckCheckpointEviction(ShaderBackend.Gpu);
        CheckBranches(ShaderBackend.Gpu);
        CheckWarmupChain(ShaderBackend.Gpu);
    }

    [Fact]
    public void WarmupChecksAutomaticBackendAndPreservesLazyPreviousStorage()
    {
        var write = Guid.NewGuid();
        var previous = Guid.NewGuid();
        var display = Guid.NewGuid();
        var asset = new MaterialAsset(Guid.NewGuid(), display)
        {
            Passes = [new(write), new(previous), new(display)]
        };
        string Source(Guid id) => id == write
            ? """
              RWTexture2D<float4> trail;
              [numthreads(1,1,1)]
              void CSMain(uint3 id : SV_DispatchThreadID)
              {
                  trail[id.xy] = float4(1, 0, 0, 1);
              }
              """
            : id == previous
                ? "Texture2D<float4> previous_trail; float4 PSMain() : SV_Target { return previous_trail.Load(int3(0,0,0)); }"
                : "Texture2D<float4> inputLayer; float4 PSMain() : SV_Target { return inputLayer.Load(int3(0,0,0)); }";
        var values = new Dictionary<string, float[]>();
        var textures = new Dictionary<string, SKImage>();
        var size = new SKSizeI(3, 2);
        foreach (var backend in new[] { ShaderBackend.Cpu, ShaderBackend.Auto })
        {
            using var program = new MaterialProgram(asset, Source, backend);
            using var history = new ShaderHistory();
            program.Advance(size, new(0, new(60)), null, null, values, textures, history);
            Assert.Equal(backend == ShaderBackend.Auto ? 3 : 2, program.LastPassCount);
            Assert.Equal(history.Backend, program.Backend);
            using var first = history.Capture();
            Assert.Equal(2L * size.Width * size.Height * 4 * sizeof(float), first.ByteCount);
            program.Advance(size, new(1, new(60)), null, null, values, textures, history);
            Assert.Equal(2, program.LastPassCount);
            using var bitmap = new SKBitmap(size.Width, size.Height);
            using var canvas = new SKCanvas(bitmap);
            program.Draw(canvas, size, new(2, new(60)), null, null, values, textures, history: history);
            Assert.Equal(3, program.LastPassCount);
            Assert.All(bitmap.Pixels, pixel => Assert.Equal(SKColors.Red, pixel));
        }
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
        using var continuation = a.CaptureForNextFrame();
        Assert.Equal(5, saved.FrameIndex);
        Assert.False(saved.NextFrameOnly);
        Assert.True(continuation.NextFrameOnly);
        Assert.Equal(saved.ByteCount, 2 * continuation.ByteCount);
        Assert.True(saved.ByteCount >= (19 * 3 + 7 * 3 * 4) * sizeof(float) * 2);
        Check(b, 5, 1);
        Check(null, 5, 1);
        Check(null, 6, 1);
        program.Advance(new(7, 3), At(6), null, null, values, textures, a);
        Assert.Equal(2, program.LastPassCount);
        Assert.Equal(6, a.FrameIndex);
        Check(a, 6, 3);
        Assert.Equal(3, program.LastPassCount);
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

        // Restoring a continuation after later writes must preserve both the buffer and the texture.
        a.Restore(continuation);
        continuation.Dispose();
        Assert.Throws<InvalidOperationException>(() => Check(a, 5, 2));
        Assert.Throws<InvalidOperationException>(() => Check(a, 7, 4));
        using var pending = a.Capture();
        Assert.True(pending.NextFrameOnly);
        Check(a, 6, 3);
        Check(a, 6, 3);
        Check(a, 7, 4);
        b.Restore(pending);
        Assert.Throws<InvalidOperationException>(() => Check(b, 5, 2));
        Check(b, 6, 3);
        using var restored = b.Capture();
        Assert.False(restored.NextFrameOnly);
        Assert.Equal(saved.ByteCount, restored.ByteCount);
        b.Restore(pending);
        b.Reset();
        Check(b, 5, 1);
    }

    private static void CheckCheckpointEviction(ShaderBackend backend)
    {
        var update = Guid.NewGuid();
        var display = Guid.NewGuid();
        var asset = new MaterialAsset(Guid.NewGuid(), display) { Passes = [new(update), new(display)] };
        string Source(Guid id) => id == update
            ? """
              RWTexture2D<float4> trail;
              Texture2D<float4> previous_trail;
              [numthreads(1,1,1)]
              void CSMain(uint3 id : SV_DispatchThreadID)
              {
                  float prior = previous_trail.Load(int3(id.xy, 0)).x;
                  trail[id.xy] = float4(trail[id.xy].x + 0.03125, prior, 0, 1);
              }
              """
            : "Texture2D<float4> trail; float4 PSMain(float4 p : SV_Position) : SV_Target { return trail.Load(int3(p.xy,0)); }";
        using var program = new MaterialProgram(asset, Source, backend);
        using var live = new ShaderHistory();
        using var fork = new ShaderHistory();
        using var bitmap = new SKBitmap(7, 3);
        using var canvas = new SKCanvas(bitmap);
        var values = new Dictionary<string, float[]>();
        var textures = new Dictionary<string, SKImage>();
        void Check(ShaderHistory history, int index)
        {
            canvas.Clear();
            program.Draw(canvas, bitmap.Info.Size, new(index, new(60)), null, null, values, textures, history: history);
            Assert.All(bitmap.Pixels, pixel =>
            {
                Assert.InRange(Math.Abs(pixel.Red - (index + 1) * 255d / 32), 0, 1);
                Assert.InRange(Math.Abs(pixel.Green - index * 255d / 32), 0, 1);
            });
        }

        Check(live, 0);
        Check(live, 1);
        using var pinned = live.Capture();
        using var continuation = live.CaptureForNextFrame();
        Check(live, 2);
        Check(live, 3);
        for (var index = 4; index < 20; index += 2)
        {
            // Snapshots pin both sides. Reuse only released storage and initialize both sides from live history.
            using var evicted = live.Capture();
            Check(live, index);
            Check(live, index + 1);
        }
        live.Reset();
        fork.Restore(pinned);
        Check(fork, 1);
        Check(fork, 2);
        // The original pool no longer exists. A failed submission must leave the restored state intact.
        fork.Restore(continuation);
        Assert.Throws<InvalidOperationException>(() =>
            program.Advance(new(8, 3), new(2, new(60)), null, null, values, textures, fork));
        Assert.Equal(1, fork.FrameIndex);
        Assert.Throws<InvalidOperationException>(() => Check(fork, 1));
        Check(fork, 2);
        Check(fork, 3);
    }

    private static void CheckWarmupChain(ShaderBackend backend)
    {
        // Two read-only image passes forward history to the next writer. Only trailing presentation and grading may be pruned.
        var update = Guid.NewGuid();
        var trail = Guid.NewGuid();
        var display = Guid.NewGuid();
        var bridge = Guid.NewGuid();
        var accumulate = Guid.NewGuid();
        var present = Guid.NewGuid();
        var sources = new Dictionary<Guid, string>
        {
            [update] = UPDATE,
            [trail] = TRAIL,
            [display] = DISPLAY,
            [bridge] = """
                Texture2D<float4> inputLayer;
                float4 PSMain(float4 p : SV_Position) : SV_Target
                {
                    return inputLayer.Load(int3(p.xy, 0)) * float4(.5, 1, 1, 1);
                }
                """,
            [accumulate] = """
                Texture2D<float4> branch;
                RWTexture2D<float4> echo;
                Texture2D<float4> previous_echo;
                [numthreads(1,1,1)]
                void CSMain(uint3 id : SV_DispatchThreadID)
                {
                    float4 v = branch.Load(int3(id.xy, 0));
                    echo[id.xy] = float4(previous_echo.Load(int3(id.xy, 0)).x + v.x, v.y, 0, 1);
                }
                """,
            [present] = """
                Texture2D<float4> echo;
                float4 PSMain(float4 p : SV_Position) : SV_Target
                {
                    return echo.Load(int3(p.xy, 0));
                }
                """
        };
        var asset = new MaterialAsset(Guid.NewGuid(), present)
        {
            Passes =
            [
                new(update) { ElementCount = 19 }, new(display) { Enabled = false }, new(trail), new(display),
                new(bridge), new(accumulate) { Inputs = new() { ["branch"] = 4 } }, new(present), new(bridge)
            ]
        };
        using var program = new MaterialProgram(asset, id => sources[id], backend);
        using var sequential = new ShaderHistory();
        using var sparse = new ShaderHistory();
        using var bitmap = new SKBitmap(7, 3);
        using var canvas = new SKCanvas(bitmap);
        var values = new Dictionary<string, float[]>();
        var textures = new Dictionary<string, SKImage>();
        var size = new SKSizeI(bitmap.Width, bitmap.Height);
        SKColor[] Draw(ShaderHistory history, int index)
        {
            canvas.Clear(SKColors.Black);
            program.Draw(canvas, size, new(index, new(60)), null, null, values, textures, history: history);
            Assert.Equal(7, program.LastPassCount);
            return bitmap.Pixels;
        }

        for (var index = 0; index < 3; index++)
        {
            Draw(sequential, index);
            program.Advance(size, new(index, new(60)), null, null, values, textures, sparse);
            Assert.Equal(5, program.LastPassCount);
            using var reference = sequential.Capture();
            using var actual = sparse.Capture();
            Assert.Equal(reference.ByteCount, actual.ByteCount);
            Assert.Equal(reference.FrameIndex, actual.FrameIndex);
        }
        var expected = Draw(sequential, 3);
        Assert.All(expected, color =>
        {
            Assert.InRange((int)color.Red, 79, 80);
            Assert.InRange((int)color.Green, 127, 128);
        });
        Assert.Equal(expected, Draw(sparse, 3));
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
