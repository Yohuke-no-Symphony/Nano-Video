using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Rendering;

// Audio time sets the presentation window. Evaluate the project at the timeline frame and rational frame rate.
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
        // With a frame cap, advance skipped source frames between displays. Prefetch up to three display windows.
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
        // Absolute time avoids cumulative step error. At 60 to 24 fps the first source frames are 0, 2, 5 and 7.
        return checked((long)((Int128)slot * Timeline.Numerator * Display.Denominator /
            ((Int128)Display.Numerator * Timeline.Denominator)));
    }
}
