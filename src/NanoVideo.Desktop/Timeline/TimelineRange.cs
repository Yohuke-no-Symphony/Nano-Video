using NanoVideo.Core.Projects;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Timeline;

internal readonly record struct TimelineRange(VideoTime Duration, VideoTime Start, VideoTime Span)
{
    private const double FIT_CONTENT_FRACTION = .9;
    private const double TRAILING_FRACTION = .5;

    public VideoTime ContentDuration { get; init; } = Duration;
    public VideoTime MinimumSpan => Math.Min(1d / AudioMix.SAMPLE_RATE, ContentDuration);
    public VideoTime MaximumSpan => ContentDuration / FIT_CONTENT_FRACTION;
    public VideoTime Extent => ContentDuration + Span * TRAILING_FRACTION;
    public VideoTime MaximumStart => Math.Max(0, Extent - Span);

    public TimelineRange Fit() => this with { Start = 0, Span = MaximumSpan };

    public VideoTime At(double fraction) => Start + Math.Clamp(fraction, 0, 1) * Span;
    public double Pixel(VideoTime seconds, double width) => Span > 0 ? (seconds - Start) * width / Span : 0;

    public TimelineRange Zoom(double factor, double anchor)
    {
        if (Span <= 0 || !double.IsFinite(factor) || factor <= 0)
        {
            return this;
        }
        var next = Math.Clamp(Span / factor, MinimumSpan, MaximumSpan);
        return (this with { Span = next }).MoveTo(anchor - (anchor - Start) * next / Span);
    }

    /// <summary>Anchor the opposite edge and infer the span from the handle ratio. Use the remaining width when the right edge reaches its limit.</summary>
    public TimelineRange ResizeEdge(bool left, double fractionDelta)
    {
        if (ContentDuration <= 0 || fractionDelta == 0)
        {
            return this;
        }
        var edge = left ? Start : Start + Span;
        var anchor = left ? Start + Span : Start;
        var fraction = Math.Clamp(edge / Extent + fractionDelta, 0, 1);
        var span = left
            ? (anchor - fraction * ContentDuration) / (1 + fraction * TRAILING_FRACTION)
            : (fraction * ContentDuration - anchor) / (1 - fraction * TRAILING_FRACTION);
        if (left)
        {
            var remaining = 1 - fraction;
            span = Math.Min(span, remaining * ContentDuration / (1 - remaining * TRAILING_FRACTION));
        }
        var next = Math.Clamp(span, MinimumSpan, MaximumSpan);
        return (this with { Span = next }).MoveTo(left ? anchor - next : anchor);
    }

    public TimelineRange Pan(VideoTime seconds) => MoveTo(Start + seconds);

    public TimelineRange PanPixels(double distance, double width) => Pan(-distance / Math.Max(1, width) * Span);

    public TimelineRange MoveTo(VideoTime start) => this with { Start = Math.Clamp(start, 0, MaximumStart) };

    public static string Format(VideoTime time, bool milliseconds = true, bool microseconds = false) =>
        time.FormatClock(milliseconds, microseconds, compact: true);
}
