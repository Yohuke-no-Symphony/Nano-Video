using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelineCursor : Control
{
    private readonly PlaybackViewModel model;

    public TimelineCursor(PlaybackViewModel model)
    {
        this.model = model;
        WorkbenchTheme.Watch(this);
    }

    private static readonly StreamGeometry marker = StreamGeometry.Parse("M -5,0 L 5,0 5,6 0,11 -5,6 Z");

    internal event Action<DrawingContext>? Recorded;

    public override void Render(DrawingContext context)
    {
        var x = model.Range.Pixel(model.Position, Bounds.Width);
        if (model.Range.Duration <= 0 || x < 0 || x > Bounds.Width)
        {
            return;
        }
        using var transform = context.PushTransform(Matrix.CreateTranslation(x, 0));
        context.DrawLine(TimelinePaint.Playhead, new(0, 6), new(0, Bounds.Height));
        context.DrawGeometry(TimelinePaint.Playhead.Brush, null, marker);
        Recorded?.Invoke(context);
    }
}
