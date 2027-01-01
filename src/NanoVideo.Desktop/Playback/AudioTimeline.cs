using Avalonia;
using Avalonia.Media;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Playback;

internal sealed class AudioTimeline : TimelineScrubber
{
    private readonly float[] peaks;
    private readonly double start;
    private readonly double? sourceLength;

    public AudioTimeline(PlaybackViewModel model, float[] peaks, double start = 0, double? sourceLength = null) : base(model)
    {
        this.peaks = peaks;
        this.start = start;
        this.sourceLength = sourceLength;
        WorkbenchTheme.Watch(this);
    }

    private static IBrush Fill => WorkbenchTheme.Brush("WorkbenchClipAudio");
    private static Pen WavePen => WorkbenchTheme.Stroke("WorkbenchEnvelope");
    private static Pen CenterPen => WorkbenchTheme.Stroke("WorkbenchGuide");

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Fill, new(Bounds.Size));
        DrawWaveform(context, Range, Bounds.Size, peaks, -start, sourceLength ?? Range.Duration, WavePen);
    }

    internal static void DrawWaveform(DrawingContext context, TimelineRange range, Size size, float[] values,
        double offset, double length, Pen pen)
    {
        var half = size.Height / 2;
        if (values.Length == 0 || length <= 0 || range.Span <= 0 || size.Width <= 0 ||
            offset >= range.Start + range.Span || offset + length <= range.Start)
        {
            return;
        }
        var left = range.Pixel(offset, size.Width);
        var right = range.Pixel(offset + length, size.Width);
        context.DrawLine(CenterPen, new(Math.Max(left, 0), half), new(Math.Min(right, size.Width), half));
        var step = values.Length / (right - left);
        // Preserve peaks within each pixel interval so short transients survive horizontal zooming.
        for (var x = Math.Max(0, Math.Floor(left)); x < Math.Min(size.Width, right); x++)
        {
            var first = Math.Clamp((int)((x - left) * step), 0, values.Length - 1);
            var last = Math.Clamp((int)Math.Ceiling((x + 1 - left) * step), first + 1, values.Length);
            var peak = 0f;
            for (var i = first; i < last; i++)
            {
                peak = Math.Max(peak, values[i]);
            }
            var h = peak * half * .93;
            context.DrawLine(pen, new(x + .5, half - h), new(x + .5, half + h));
        }
    }
}
