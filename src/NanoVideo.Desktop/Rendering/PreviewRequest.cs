using System.Diagnostics;
using NanoVideo.Core.Frames;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal readonly record struct PreviewRequest(FramePipeline Pipeline, FrameContext Frame, CancellationToken Token,
    long Generation, PreviewRender? Profile, PreviewSample? Sample, long Requested, bool Adaptive)
{
    internal PreviewSlot Slot { get; init; } = new(Frame.FrameIndex, Frame.FrameRate);
    internal long? NextSourceFrame { get; init; }
    internal bool InteractiveSeek { get; init; }
    internal long? ResumeFrom { get; init; }
    internal bool ReuseActiveScrub { get; init; }

    internal bool MatchesFullScrub(FramePipeline pipeline, FrameContext frame, long generation, CancellationToken token) =>
        InteractiveSeek && Generation == generation && Token == token && !Token.IsCancellationRequested &&
        ReferenceEquals(Pipeline, pipeline) && Frame == frame &&
        Profile is null or { OutputDivisor: 1, Exact: true, Simplified: false };

    internal async Task<(SKPicture Picture, GpuTexture? Texture)> PrepareDisplayAsync(
        CancellationToken? seek, SKPicture? candidate, CancellationToken superseded = default)
    {
        if (Sample is { } sample)
        {
            sample.WorkerStarted = Stopwatch.GetTimestamp();
        }
        var result = await Pipeline.PrepareDisplayAsync(Frame, Token, Profile,
            Requested == 0 ? null : NextSourceFrame, seek, candidate, superseded).ConfigureAwait(false);
        if (Sample is { } prepared)
        {
            prepared.Prepared = Stopwatch.GetTimestamp();
        }
        return result;
    }

    internal void RecordCompletion(GpuTexture? texture)
    {
        if (Sample is not { } sample)
        {
            return;
        }
        sample.PublicationStarted = Stopwatch.GetTimestamp();
        sample.TextureId = texture?.TraceId ?? 0;
        if (texture is not null && !sample.ReusedScrub)
        {
            sample.GpuReady = texture.ReadyAt;
            sample.UsesCompletionSignal = texture.UsesCompletionSignal;
        }
    }

    internal void Discard(SKPicture picture, GpuTexture? texture, string reason)
    {
        Sample?.MarkDiscarded(reason);
        if (texture is null)
        {
            picture.Dispose();
        }
        else
        {
            texture.ReleaseFrame(picture);
        }
    }
}
