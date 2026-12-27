using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace VisualMusic.Desktop.Timeline;

internal sealed class TimelineCursor(PlaybackViewModel model) : Control
{
    private static readonly IBrush color = Brush.Parse("#FFCA7E");
    private static readonly Pen line = new(color, 1.4);
    private static readonly StreamGeometry marker = StreamGeometry.Parse("M -5,0 L 5,0 5,6 0,11 -5,6 Z");

    public override void Render(DrawingContext context)
    {
        var x = model.Range.Pixel(model.Position, Bounds.Width);
        if (model.Range.Duration <= 0 || x < 0 || x > Bounds.Width)
        {
            return;
        }
        using var transform = context.PushTransform(Matrix.CreateTranslation(x, 0));
        context.DrawLine(line, new(0, 6), new(0, Bounds.Height));
        context.DrawGeometry(color, null, marker);
    }
}
