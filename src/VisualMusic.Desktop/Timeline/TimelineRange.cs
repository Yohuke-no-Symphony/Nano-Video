using System.Globalization;

namespace VisualMusic.Desktop.Timeline;

internal readonly record struct TimelineRange(double Duration, double Start, double Span)
{
    private const double FIT_CONTENT_FRACTION = .9;
    private const double TRAILING_FRACTION = .5;

    public double ContentDuration { get; init; } = Duration;
    public double MinimumSpan => Math.Min(1, ContentDuration);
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

    /// <summary>以另一端为锚点，按手柄在新总长中的比例反算跨度。右端抵达边界后，按剩余宽度缩放。</summary>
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

    public static string Format(double seconds, bool milliseconds = true)
    {
        var time = TimeSpan.FromSeconds(Math.Round(seconds * 1000) / 1000);
        var prefix = time.TotalHours >= 1 ? $"{(int)time.TotalHours:00}:" : "";
        return prefix + time.ToString(milliseconds ? @"mm\:ss\.fff" : @"mm\:ss", CultureInfo.InvariantCulture);
    }
}
