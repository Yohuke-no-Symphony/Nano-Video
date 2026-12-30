using NanoVideo.Media;

namespace NanoVideo.Pipeline;

// 子合成有自己的画布，不能共用根画面的并行录制队列。热身只在当前求值中保留组件结果。
internal sealed class PreviewRecording(PreviewWork? work = null, bool isWarmup = false, double? nextSeconds = null,
    PreviewVideoLease? videoLease = null)
{
    internal PreviewWork? Work { get; } = work;
    internal PreviewVideoLease? VideoLease { get; } = videoLease;
    internal bool IsWarmup { get; } = isWarmup;
    internal double? NextSeconds { get; } = nextSeconds;
    internal ComponentFrame? WarmupComponents { get; set; }
    internal Dictionary<VideoSource, double?>? VideoTargets { get; private set; }

    // 子画面延迟到父画面绘制时才使用源像素，时间和并行任务仍由各自的合成决定。
    internal PreviewRecording ForChild() => new(isWarmup: IsWarmup, videoLease: VideoLease);

    internal void TrackVideo(VideoSource video, double? target)
    {
        // 所有图层取完当前帧再预读。多处引用可能有不同时间，不能按某一个入点移动共享解码器。
        VideoTargets ??= [];
        if (!VideoTargets.TryAdd(video, target))
        {
            VideoTargets[video] = null;
        }
    }
}
