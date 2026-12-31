using NanoVideo.Core.Frames;
using NanoVideo.Pipeline;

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
}
