using SkiaSharp;
using NanoVideo.Core.Frames;

namespace NanoVideo.Rendering;

/// <summary>Uses the same absolute frame coordinates for geometric drawing and HLSL lighting composition.</summary>
public static class ScoreProbe
{
    private const string LIGHT = """
        float time;
        float energy;
        float2 resolution;
        float4 PSMain(float4 position : SV_Position) : SV_Target {
            float2 p = position.xy;
            float dx = p.x - resolution.x * 0.5;
            float dy = p.y - 808;
            float edge = dx - (40 - time) * 300;
            float distance = length(float2(max(abs(edge - 150) - 150, 0), max(abs(dy) - 32, 0)));
            float glow = exp(-distance * 0.055);
            float flash = energy * exp(-abs(dx) * 0.035 - abs(dy) * 0.007);
            float alpha = min(1, 0.6 * glow + flash);
            float3 tint = time < 40 ? float3(0, 0.75, 1) : float3(1, 0.65, 0.05);
            return float4(tint * alpha, alpha);
        }
        """;

    public static void Draw(SKCanvas canvas, FrameContext frame, ShaderBackend backend = ShaderBackend.Auto)
    {
        DrawBackground(canvas);
        using var light = new RuntimeEffectPass(LIGHT, backend: backend);
        var age = frame.TimeSeconds - 40;
        light.Draw(canvas, new(1920, 1080), frame, age < 0 ? 0 : (float)Math.Exp(-age * 8));
        DrawBar(canvas, frame);
    }

    public static void DrawGeometry(SKCanvas canvas, FrameContext frame)
    {
        DrawBackground(canvas);
        DrawBar(canvas, frame);
    }

    private static void DrawBackground(SKCanvas canvas)
    {
        GeometryPass.Draw(canvas, [new(0, 0, 1920, 1080, 0xff0a182c)]);
    }

    private static void DrawBar(SKCanvas canvas, FrameContext frame)
    {
        var x = (float)(960 + (40 - frame.TimeSeconds) * 300);
        var color = frame.TimeSeconds < 40 ? 0xff00dcff : 0xffffe040;
        GeometryPass.Draw(canvas, [
            new(959, 680, 2, 256, 0xffffffff),
            new(x, 776, 300, 64, color)
        ]);
    }
}
