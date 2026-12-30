using NanoVideo.Core.Frames;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Rendering;

internal readonly record struct PreviewRequest(FramePipeline Pipeline, FrameContext Frame, CancellationToken Token,
    long Generation, PreviewRender? Profile, PreviewSample? Sample, long Requested, bool Adaptive)
{
    internal PreviewSlot Slot { get; init; } = new(Frame.FrameIndex, Frame.FrameRate);
    internal long? NextSourceFrame { get; init; }
    internal bool InteractiveSeek { get; init; }
}
