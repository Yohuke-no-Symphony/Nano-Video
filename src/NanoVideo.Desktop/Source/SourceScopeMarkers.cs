using NanoVideo.Core.Projects;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Source;

internal sealed class SourceScopeMarkers : Control
{
    private static readonly IBrush dimmed = Brush.Parse("#850C1016");
    private static IBrush PlateBrush => WorkbenchTheme.Brush("WorkbenchSurface");
    private TimelineRange range;
    private EventScore? score;
    private double time;
    private double start;
    private double end;

    public double ReadoutWidth(double width) => score is null || width < 210 ? 0 : width < 420 ? 88 : 112;

    public void SetRange(TimelineRange range, EventScore? score)
    {
        this.range = range;
        this.score = score;
        InvalidateVisual();
    }

    public void SetPlayhead(VideoTime time, VideoTime start, VideoTime end)
    {
        this.time = time;
        this.start = start;
        this.end = end;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        if (range.Span <= 0 || width <= 0 || height <= 0)
        {
            return;
        }
        var left = range.Pixel(start, width);
        var right = range.Pixel(end, width);
        if (left > 0)
        {
            context.FillRectangle(dimmed, new(0, 0, Math.Min(width, left), height));
        }
        if (right < width)
        {
            context.FillRectangle(dimmed, new(Math.Max(0, right), 0, width - Math.Max(0, right), height));
        }
        if (left >= 0 && left < width)
        {
            context.DrawLine(TimelinePaint.Active, new(left + .5, 0), new(left + .5, height));
            context.FillRectangle(TimelinePaint.Accent, new(left, 0, 7, 3));
        }
        if (right > 0 && right <= width)
        {
            context.DrawLine(TimelinePaint.Active, new(right - .5, 0), new(right - .5, height));
            context.FillRectangle(TimelinePaint.Accent, new(right - 7, 0, 7, 3));
        }
        var x = range.Pixel(time, width);
        if (x >= 0 && x <= width)
        {
            context.DrawLine(TimelinePaint.Playhead, new(x, 0), new(x, height));
            context.FillRectangle(TimelinePaint.Transition, new(x - 3, 0, 6, 4), 1);
        }
        var readout = ReadoutWidth(width);
        if (readout > 0 && score?.PositionAt(time) is { } beat)
        {
            var text = $"{beat.Bar}.{beat.Beat}  ·  {beat.Bpm:0.#} BPM";
            context.FillRectangle(PlateBrush, new(width - readout, 2, readout - 3, 15), 2);
            TimelinePaint.Label(context, text, width - readout + 5, 9, readout - 8, TimelinePaint.Text, 10);
        }
    }
}
