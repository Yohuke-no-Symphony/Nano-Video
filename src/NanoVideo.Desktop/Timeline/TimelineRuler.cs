using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelineRuler(PlaybackViewModel model) : TimelineScrubber(model)
{
    private static readonly IBrush background = Brush.Parse("#242629");
    private static readonly IBrush color = Brush.Parse("#B7BFC4");
    private static readonly Pen tick = new(Brush.Parse("#667179"));

    public override void Render(DrawingContext context)
    {
        Draw(context, Range, Bounds.Size);
    }

    public static void Draw(DrawingContext context, TimelineRange range, Size size)
    {
        var width = size.Width;
        context.FillRectangle(background, new(size));
        if (range.Span <= 0 || width <= 0)
        {
            return;
        }
        var step = Step(range, width);
        var begin = (long)Math.Floor(range.Start / step);
        var end = (long)Math.Floor((range.Start + range.Span) / step);
        var spacing = step * width / range.Span;
        var nextLabel = 0d;
        for (var i = begin; i <= end; i++)
        {
            var time = i * step;
            var x = range.Pixel(time, width);
            for (var j = 0; j < 5; j++)
            {
                var mark = Math.Floor(x + j * spacing / 5) + .5;
                context.DrawLine(tick, new(mark, size.Height - (j == 0 ? 10 : 4)), new(mark, size.Height));
            }
            if (x < nextLabel)
            {
                continue;
            }
            var stamp = TimelineRange.Format(time, step < 1, step < .001);
            using var layout = new TextLayout(stamp, Typeface.Default, 10, color);
            if (x + 4 + layout.Width <= width)
            {
                layout.Draw(context, new(x + 4, 2));
                nextLabel = x + layout.Width + 8;
            }
        }
    }

    internal static double Step(TimelineRange range, double width)
    {
        var interval = range.Span / width * (range.Span < 1 ? 96 : range.Span <= 10 || range.Extent >= 3600 ? 78 : 58);
        ReadOnlySpan<double> steps = [1e-6, 2e-6, 5e-6, 1e-5, 2e-5, 5e-5, .0001, .0002, .0005,
            .001, .002, .005, .01, .02, .05, .1, .2, .5, 1, 2, 5, 10, 15, 30, 60, 120, 300, 600, 900, 1800, 3600];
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
