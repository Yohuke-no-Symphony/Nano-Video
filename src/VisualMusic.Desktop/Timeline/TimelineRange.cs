using System.Globalization;

namespace VisualMusic.Desktop.Timeline;

internal readonly record struct TimelineRange(double Duration, double Start, double Span)
{
    public double At(double fraction) => Start + Math.Clamp(fraction, 0, 1) * Span;
    public double Pixel(double seconds, double width) => Span > 0 ? (seconds - Start) * width / Span : 0;

    public TimelineRange Zoom(double factor, double anchor)
    {
        if (Duration <= 0)
        {
            return this;
        }
        var next = Math.Clamp(Span / factor, Math.Min(1, Duration), Duration);
        var start = anchor - (anchor - Start) * next / Span;
        return new(Duration, Math.Clamp(start, 0, Duration - next), next);
    }

    public TimelineRange Pan(double seconds) => this with { Start = Math.Clamp(Start + seconds, 0, Duration - Span) };

    public static string Format(double seconds, bool milliseconds = true)
    {
        var time = TimeSpan.FromSeconds(Math.Round(seconds * 1000) / 1000);
        var prefix = time.TotalHours >= 1 ? $"{(int)time.TotalHours:00}:" : "";
        return prefix + time.ToString(milliseconds ? @"mm\:ss\.fff" : @"mm\:ss", CultureInfo.InvariantCulture);
    }
}
