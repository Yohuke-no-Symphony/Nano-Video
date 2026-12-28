using SkiaSharp;
using NanoVideo.Core.Frames;
using NanoVideo.Localization;

namespace NanoVideo.Rendering;

/// <summary>编译一次 SkSL，使用当前帧参数绘制到调用方提供的画布。</summary>
public sealed class RuntimeEffectPass : IDisposable
{
    private readonly SKRuntimeEffect effect;

    public RuntimeEffectPass(string source)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        effect = SKRuntimeEffect.CreateShader(source, out var errors)
            ?? throw new ArgumentException(errors, nameof(source));
        var unknown = effect.Uniforms.Except(["resolution", "time", "energy", "motion", "tint", "bandCount",
                "progress", "chapter", "chapterTime", "chapterProgress", "anchor", "clipTime", "sourceTime"])
            .Concat(effect.Children.Except(["inputLayer", "inputLayerB", "score", "spectrum"])).ToArray();
        if (unknown.Length > 0)
        {
            effect.Dispose();
            throw new ArgumentException(LanguageCatalog.Format("RenderUnboundSkSL", string.Join(", ", unknown)), nameof(source));
        }
    }

    public bool UsesInput => effect.Children.Contains("inputLayer");
    public bool UsesInputB => effect.Children.Contains("inputLayerB");

    public void Draw(SKCanvas canvas, SKSizeI size, FrameContext frame, float energy, SKImage? input = null,
        SKImage? score = null, float motion = 1, uint tint = 0xFFFFFFFF, float[]? bands = null,
        SKImage? inputB = null, float progress = 0)
    {
        using var uniforms = new SKRuntimeEffectUniforms(effect);
        void Set(string key, double value)
        {
            if (uniforms.Contains(key))
            {
                uniforms[key] = (float)value;
            }
        }
        Set("progress", progress);
        Set("chapter", frame.Chapter.Index);
        Set("chapterTime", frame.Chapter.ElapsedSeconds);
        Set("chapterProgress", frame.Chapter.Progress);
        Set("clipTime", frame.ClipSeconds);
        Set("sourceTime", frame.ClipSourceSeconds);
        if (uniforms.Contains("anchor"))
        {
            uniforms["anchor"] = new SKPoint(frame.Anchor.X, frame.Anchor.Y);
        }
        if (uniforms.Contains("resolution"))
        {
            uniforms["resolution"] = new SKSize(size.Width, size.Height);
        }
        if (uniforms.Contains("time"))
        {
            uniforms["time"] = (float)frame.TimeSeconds;
        }
        if (uniforms.Contains("energy"))
        {
            uniforms["energy"] = energy;
        }

        if (uniforms.Contains("motion"))
        {
            uniforms["motion"] = motion;
        }
        if (uniforms.Contains("tint"))
        {
            uniforms["tint"] = new SKColor(tint);
        }
        if (uniforms.Contains("bandCount"))
        {
            uniforms["bandCount"] = (float)(bands?.Length ?? 0);
        }

        using var children = new SKRuntimeEffectChildren(effect);
        using var second = UsesInputB ? inputB?.ToShader() ?? SKShader.CreateColor(SKColors.Transparent) : null;
        if (second is not null)
        {
            children["inputLayerB"] = second;
        }
        using var samples = children.Contains("spectrum") ? Spectrum(bands ?? []) : null;
        using var spectrum = samples?.ToRawShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp,
            new SKSamplingOptions(SKFilterMode.Nearest));
        if (spectrum is not null)
        {
            children["spectrum"] = spectrum;
        }
        using var layer = children.Contains("inputLayer")
            ? input?.ToShader() ?? SKShader.CreateColor(SKColors.Transparent)
            : null;
        if (layer != null)
        {
            children["inputLayer"] = layer;
        }
        using var data = children.Contains("score")
            ? (score ?? throw new ArgumentNullException(nameof(score))).ToRawShader(
                SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Nearest))
            : null;
        if (data != null)
        {
            children["score"] = data;
        }

        using var shader = effect.ToShader(uniforms, children)
            ?? throw new InvalidOperationException(LanguageCatalog.Get("RenderShaderFailed"));
        using var paint = new SKPaint { Shader = shader };
        canvas.DrawRect(0, 0, size.Width, size.Height, paint);
    }

    private static SKImage Spectrum(float[] bands)
    {
        using var row = new SKBitmap(Math.Max(1, bands.Length), 1, SKColorType.Rgba8888, SKAlphaType.Opaque);
        row.Erase(SKColors.Black);
        for (var i = 0; i < bands.Length; i++)
        {
            var value = (byte)Math.Round(Math.Clamp(bands[i], 0, 1) * 255);
            row.SetPixel(i, 0, new SKColor(value, value, value));
        }
        row.SetImmutable();
        return SKImage.FromBitmap(row);
    }

    public void Dispose()
    {
        effect.Dispose();
    }
}
