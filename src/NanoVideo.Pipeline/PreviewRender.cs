using System.Diagnostics;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed class PreviewRender
{
    private long scriptStart;
    private long shaderStart;

    internal PreviewRender(int divisor = 1)
    {
        if (divisor is not (1 or 2 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(divisor));
        }
        Divisor = divisor;
    }

    internal bool Simplified { get; init; }
    internal int Divisor { get; private set; }
    internal int ProxyHits { get; set; }
    internal int ProxyMisses { get; set; }
    internal int ScrubHits { get; set; }
    internal long ReplayedFrames { get; set; }
    internal long OmittedHistoryLayers { get; set; }
    internal long CheckpointBytes { get; set; }
    internal TimeSpan Video { get; set; }
    internal TimeSpan RasterInput { get; set; }
    internal int DirectVideoInputs { get; set; }
    internal string? Decoder { get; set; }
    internal TimeSpan Script { get; private set; }
    internal TimeSpan Shader { get; private set; }
    internal ShaderBackend? Backend { get; private set; }

    internal void UseOriginal() => Divisor = 1;

    internal void IncludeMaterial(PreviewRender other)
    {
        Shader += other.Shader;
        Backend ??= other.Backend;
        RasterInput += other.RasterInput;
        DirectVideoInputs += other.DirectVideoInputs;
    }

    internal SKSizeI RasterSize(SKSizeI size) =>
        new((size.Width - 1) / Divisor + 1, (size.Height - 1) / Divisor + 1);

    internal void BeginScript() => scriptStart = Stopwatch.GetTimestamp();
    internal void EndScript() => Script += Stopwatch.GetElapsedTime(scriptStart);
    internal void BeginShader() => shaderStart = Stopwatch.GetTimestamp();

    internal void EndShader(ShaderBackend? backend = null)
    {
        Backend = backend ?? Backend;
        Shader += Stopwatch.GetElapsedTime(shaderStart);
    }
}
