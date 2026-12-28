using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace VisualMusic.Desktop.Timeline;

internal sealed class TimelineRuler(PlaybackViewModel model) : TimelineScrubber(model)
{
    private static readonly IBrush background = Brush.Parse("#242629");
    private static readonly IBrush color = Brush.Parse("#B7BFC4");
    private static readonly Pen tick = new(Brush.Parse("#667179"));

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        context.FillRectangle(background, new(Bounds.Size));
        if (Range.Span <= 0 || width <= 0)
        {
            return;
        }
        var step = Step(Range, width);
        var minor = step / 5;
        var begin = (long)Math.Ceiling(Range.Start / minor);
        var end = (long)Math.Floor((Range.Start + Range.Span) / minor);
        for (var i = begin; i <= end; i++)
        {
            var time = i * minor;
            var x = Math.Floor(Range.Pixel(time, width)) + .5;
            var label = i % 5 == 0;
            context.DrawLine(tick, new(x, Bounds.Height - (label ? 10 : 4)), new(x, Bounds.Height));
            if (label && x + 38 < width)
            {
                var stamp = TimelineRange.Format(time, step < 1);
                using var layout = new TextLayout(stamp, Typeface.Default, 10, color);
                layout.Draw(context, new(x + 4, 2));
            }
        }
    }

    internal static double Step(TimelineRange range, double width)
    {
        var interval = range.Span / width * (range.Span <= 10 || range.Duration >= 3600 ? 78 : 58);
        ReadOnlySpan<double> steps = [.05, .1, .2, .5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];
        foreach (var step in steps)
        {
            if (step >= interval)
            {
                return step;
            }
        }
        return 3600 * Math.Ceiling(interval / 3600);
    }
}
