using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Pipeline;

// Nested compositions use their own canvases and require separate recording queues. Warmup retains component results only for the current evaluation.
internal sealed class PreviewRecording(PreviewWork? work = null, bool isWarmup = false, VideoTime? nextSeconds = null,
    PreviewVideoLease? videoLease = null, (CancellationToken Token, PreviewVideoFrames Frames)? seek = null)
{
    // Interrupt only at a complete root step. Playback keeps sequential decoding and no seek frame cache.
    internal CancellationToken Interrupted { get; init; }
    internal PreviewWork? Work { get; } = work;
    internal PreviewVideoLease? VideoLease { get; } = videoLease;
    internal bool IsWarmup { get; } = isWarmup;
    internal (CancellationToken Token, PreviewVideoFrames Frames)? Seek { get; } = seek;
    internal VideoTime? NextSeconds { get; } = nextSeconds;
    internal ComponentFrame? WarmupComponents { get; set; }
    internal Dictionary<VideoSource, double?>? VideoTargets { get; private set; }

    // Child frames use source pixels during parent drawing. Each composition still controls its own timing and tasks.
    internal PreviewRecording ForChild() => new(isWarmup: IsWarmup, videoLease: VideoLease, seek: Seek);

    internal void TrackVideo(VideoSource video, double? target)
    {
        // Prefetch after all layers finish reading this frame. Multiple references can use different times, so a single in point cannot determine the shared decoder position.
        VideoTargets ??= [];
        if (!VideoTargets.TryAdd(video, target))
        {
            VideoTargets[video] = null;
        }
    }
}
