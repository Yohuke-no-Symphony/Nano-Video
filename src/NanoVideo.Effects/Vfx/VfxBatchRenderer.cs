using NanoVideo.Core.Frames;
using NanoVideo.Core.Vfx;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>Particle state comes from a fixed-step simulator. One instanced draw submits all sprites. Preview and export share the same parameters.</summary>
public sealed class VfxBatchRenderer(ShaderBackend backend = ShaderBackend.Auto) : IDisposable
{
    private const string SHADER = """
        StructuredBuffer<float4> sprites;
        StructuredBuffer<float4> colors;
        Texture2D particleTexture;
        SamplerState particleSampler;
        float2 logicalSize;
        float2 resolution;
        float glow;
        float textured;

        float4 VSMain(float2 p : POSITION, float2 uv : TEXCOORD0, uint id : SV_InstanceID,
                      out float3 shape : TEXCOORD0, out float4 color : TEXCOORD1) : SV_Position
        {
            float4 sprite = sprites[id];
            float extent = 1 + 3 * glow;
            float2 center = sprite.xy * float2(2, -2) / logicalSize + float2(-1, 1);
            float2 offset = 2 * p * sprite.z * extent / logicalSize;
            float scale = min(resolution.x, resolution.y) / min(logicalSize.x, logicalSize.y);
            color = colors[id];
            shape = float3((2 * uv - 1) * extent, sprite.z * scale);
            return float4(center + offset, 0, 1);
        }

        float4 PSMain(float3 shape : TEXCOORD0, float4 color : TEXCOORD1) : SV_Target
        {
            float radius = length(shape.xy);
            float coverage = saturate((1 - radius) * shape.z + 0.5);
            float4 ink = float4(color.rgb, 1) * color.a;
            float4 core = ink * coverage;
            if (textured > 0)
            {
                float4 sprite = particleTexture.Sample(particleSampler, shape.xy * 0.5 + 0.5);
                core = all(abs(shape.xy) <= 1) ? ink * sprite : 0;
            }
            float halo = saturate(0.55 * glow) * saturate(1 - radius / (1 + 3 * glow));
            return core + (1 - core.a) * halo * ink;
        }
        """;

    private readonly RuntimeEffectPass pass = new(SHADER, backend: backend, meshColumns: 1, meshRows: 1,
        blendInstances: true);

    public ShaderBackend Backend => pass.Backend;

    public void Draw(SKCanvas canvas, SKSizeI size, VfxFrame frame, SKImage? texture = null, bool simplified = false) =>
        Draw(canvas, size, size, frame, texture, simplified);

    /// <summary>Keep geometry and trails in logical coordinates. Only the offscreen sprite target and edge coverage use raster pixels.</summary>
    public void Draw(SKCanvas canvas, SKSizeI size, SKSizeI raster, VfxFrame frame, SKImage? texture = null, bool simplified = false)
    {
        if (frame.Particles.Length == 0)
        {
            return;
        }
        var sprites = new float[checked(frame.Particles.Length * 4)];
        var colors = new float[sprites.Length];
        for (var i = 0; i < frame.Particles.Length; i++)
        {
            var (center, radius, color) = VfxRenderer.Sprite(size, frame, frame.Particles[i]);
            var j = i * 4;
            sprites[j] = center.X;
            sprites[j + 1] = center.Y;
            sprites[j + 2] = radius;
            colors[j] = color.Red / 255f;
            colors[j + 1] = color.Green / 255f;
            colors[j + 2] = color.Blue / 255f;
            colors[j + 3] = color.Alpha / 255f;
        }
        var values = new Dictionary<string, float[]>
        {
            ["sprites"] = sprites, ["colors"] = colors, ["glow"] = [simplified ? 0 : (float)frame.Settings.Glow],
            ["textured"] = [texture is null ? 0 : 1], ["logicalSize"] = [size.Width, size.Height]
        };
        var textures = texture is null ? null : new Dictionary<string, SKImage> { ["particleTexture"] = texture };
        var context = new FrameContext(0, new(VfxSimulation.STEPS_PER_SECOND)) { AnimationSeconds = frame.Seconds };
        if (!simplified)
        {
            VfxRenderer.DrawTrails(canvas, size, frame);
        }
        pass.Draw(canvas, raster, context, 1, values: values, textures: textures,
            destination: size, instanceCount: frame.Particles.Length);
    }

    public void Dispose() => pass.Dispose();
}
