using System.Globalization;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Timeline;

internal readonly record struct TimelineRange(double Duration, double Start, double Span)
{
    private const double FIT_CONTENT_FRACTION = .9;
    private const double TRAILING_FRACTION = .5;

    public double ContentDuration { get; init; } = Duration;
    public double MinimumSpan => Math.Min(1d / AudioMix.SAMPLE_RATE, ContentDuration);
    public double MaximumSpan => ContentDuration / FIT_CONTENT_FRACTION;
    public double Extent => ContentDuration + Span * TRAILING_FRACTION;
    public double MaximumStart => Math.Max(0, Extent - Span);

    public TimelineRange Fit() => this with { Start = 0, Span = MaximumSpan };

    public double At(double fraction) => Start + Math.Clamp(fraction, 0, 1) * Span;
    public double Pixel(double seconds, double width) => Span > 0 ? (seconds - Start) * width / Span : 0;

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

    public TimelineRange Pan(double seconds) => MoveTo(Start + seconds);

    public TimelineRange MoveTo(double start) => this with { Start = Math.Clamp(start, 0, MaximumStart) };

    public static string Format(double seconds, bool milliseconds = true, bool microseconds = false)
    {
        var ticks = microseconds ? TimeSpan.TicksPerMicrosecond : TimeSpan.TicksPerMillisecond;
        var time = TimeSpan.FromTicks((long)Math.Round(seconds * (TimeSpan.TicksPerSecond / ticks)) * ticks);
        var prefix = time.TotalHours >= 1 ? $"{(int)time.TotalHours:00}:" : "";
        var format = microseconds ? @"mm\:ss\.ffffff" : milliseconds ? @"mm\:ss\.fff" : @"mm\:ss";
        return prefix + time.ToString(format, CultureInfo.InvariantCulture);
    }
}
