using System.Diagnostics;
using NanoVideo.Media;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed class PreviewRender
{
    private long scriptStart;
    private long shaderStart;
    private long textTicks;
    private List<VideoReadTiming>? videoReads;

    internal PreviewRender(int divisor = 1)
    {
        if (divisor is not (1 or 2 or 4))
        {
            throw new ArgumentOutOfRangeException(nameof(divisor));
        }
        OutputDivisor = Divisor = divisor;
    }

    internal bool Simplified { get; init; }
    internal bool Exact { get; init; }
    internal int OutputDivisor { get; }
    internal int Divisor { get; private set; }
    internal long ExportDrawStarted { get; set; }
    internal int ProxyHits { get; set; }
    internal int ProxyMisses { get; set; }
    internal int ScrubHits { get; set; }
    internal long ReplayedFrames { get; set; }
    internal long OmittedHistoryLayers { get; set; }
    internal long CheckpointBytes { get; set; }
    internal int FeedbackRestores { get; set; }
    internal long FeedbackSteps { get; set; }
    internal TimeSpan FeedbackReplay { get; set; }
    internal TimeSpan FeedbackScripts { get; set; }
    internal int FeedbackScriptCalls { get; set; }
    internal int OmittedDrawCommands { get; set; }
    internal int OmittedParticleLayers { get; set; }
    internal int ScriptCalls { get; private set; }
    internal TimeSpan ParticleInputs { get; set; }
    internal int ParticleInputSamples { get; set; }
    internal int ParticleInputReuses { get; set; }
    internal long ParticleSteps { get; set; }
    internal int ParticleRestores { get; set; }
    internal long ParticlePeakCheckpointBytes { get; set; }
    internal TimeSpan Video { get; set; }
    internal TimeSpan ScrubPrefetch { get; set; }
    internal TimeSpan ScrubVideoWait { get; set; }
    internal bool? PrefetchReadyOnDemand { get; set; }
    internal IEnumerable<object>? VideoReads(long requested) => videoReads?.Select(read => new
    {
        read.TargetSeconds, read.Prefetch, read.Path,
        // Only managed interval hits carry a timestamp in the request clock domain.
        intervalBeforeInput = read.StoredAt is { } stored ? stored <= requested : (bool?)null,
        read.GateMs, read.WorkerQueueMs, read.NativeMs, read.SeekMs, read.CodecMs,
        read.ConversionMs, read.IndexedKeyframeSeconds, read.Seeks
    });

    internal VideoReadTiming BeginVideoRead(double seconds, bool prefetch)
    {
        var timing = new VideoReadTiming(seconds, prefetch);
        (videoReads ??= []).Add(timing);
        return timing;
    }

    internal TimeSpan Simulation { get; set; }
    internal TimeSpan Text => TimeSpan.FromTicks(Interlocked.Read(ref textTicks));
    internal void IncludeText(long start) => Interlocked.Add(ref textTicks, Stopwatch.GetElapsedTime(start).Ticks);
    internal TimeSpan RasterInput { get; set; }
    internal ShaderTransfers Transfers { get; } = new();
    internal int ImageInputHits { get; set; }
    internal int DirectVideoInputs { get; set; }
    internal int GpuVideoFrames { get; set; }
    internal int CpuVideoFrames { get; set; }
    internal string? VideoFallbackReason { get; set; }
    internal TimeSpan GpuCompose { get; set; }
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
        Transfers.Include(other.Transfers);
        ImageInputHits += other.ImageInputHits;
        DirectVideoInputs += other.DirectVideoInputs;
    }

    internal SKSizeI RasterSize(SKSizeI size) => Scale(size, Divisor);

    internal SKSizeI OutputSize(SKSizeI size) => Scale(size, OutputDivisor);

    private static SKSizeI Scale(SKSizeI size, int divisor) =>
        new((size.Width - 1) / divisor + 1, (size.Height - 1) / divisor + 1);

    // Keep vectors in logical coordinates until Skia realizes the image on the destination device.
    internal static SKImage SceneImage(SKPicture picture, SKSizeI logical, SKSizeI pixels)
    {
        var matrix = SKMatrix.CreateScale(pixels.Width / (float)logical.Width, pixels.Height / (float)logical.Height);
        var image = SKImage.FromPicture(picture, pixels, matrix);
        if (image is not null)
        {
            return image;
        }
        using var surface = SKSurface.Create(new SKImageInfo(pixels.Width, pixels.Height))
            ?? throw new InvalidOperationException(NanoVideo.Localization.LanguageCatalog.Get("PipelineShaderInput"));
        surface.Canvas.Clear();
        surface.Canvas.SetMatrix(matrix);
        surface.Canvas.DrawPicture(picture);
        return surface.Snapshot();
    }

    internal void BeginScript() => scriptStart = Stopwatch.GetTimestamp();
    internal void EndScript()
    {
        Script += Stopwatch.GetElapsedTime(scriptStart);
        ScriptCalls++;
    }
    internal void BeginShader() => shaderStart = Stopwatch.GetTimestamp();

    internal void EndShader(ShaderBackend? backend = null)
    {
        Backend = backend ?? Backend;
        Shader += Stopwatch.GetElapsedTime(shaderStart);
    }
}
