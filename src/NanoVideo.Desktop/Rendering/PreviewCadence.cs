using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Rendering;

// 音频时间划分显示时窗。工程求值始终使用时间线的帧号和有理数帧率。
internal readonly record struct PreviewCadence(FrameRate Timeline, FrameRate Display, double Start, double Duration)
{
    private static readonly Dictionary<int, FrameRate> rates = PreviewFrameRates.Choices
        .Where(value => value > 0).ToDictionary(value => value, value => new FrameRate(value));

    internal static PreviewCadence Create(FrameRate timeline, int limit, double start, double duration)
    {
        var display = (long)limit * timeline.Denominator < timeline.Numerator && rates.TryGetValue(limit, out var cap)
            ? cap : timeline;
        return new(timeline, display, start, duration);
    }

    internal bool Limited => Display != Timeline;
    internal double Interval => (double)Display.Denominator / Display.Numerator;

    internal long SlotAt(double position) => Display.FrameAt(position, Start, Duration);

    internal long Horizon(double position)
    {
        // 限帧时每张画面之间还要推进被略过的源帧。最多预取三个显示时窗。
        var lead = Limited ? .100 : .050;
        return Math.Min(SlotAt(position + lead), SlotAt(position) + FramePipeline.PREVIEW_LEAD);
    }

    internal long? NextSourceFrame(long slot) =>
        Limited && slot < SlotAt(Duration) ? SourceFrame(slot + 1) : null;

    internal long SourceFrame(long slot)
    {
        if (!Limited)
        {
            return slot;
        }
        // 绝对时钟换算避免自增步长的累积误差。例如 60 → 24 时源帧依次为 0、2、5、7。
        return checked((long)((Int128)slot * Timeline.Numerator * Display.Denominator /
            ((Int128)Display.Numerator * Timeline.Denominator)));
    }
}
