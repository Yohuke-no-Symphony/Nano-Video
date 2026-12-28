using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace VisualMusic.Desktop.Timeline;

internal sealed class TimelineMinimapThumb(PlaybackViewModel model) : Control
{
    private const double MINIMUM_WIDTH = 18;
    private static readonly IBrush shade = Brush.Parse("#660A0C10");
    private static readonly IBrush highlight = Brush.Parse("#2073D8C1");
    private static readonly Pen border = new(TimelinePaint.Accent);
    private static readonly Pen grip = new(Brush.Parse("#28514C"));

    public Rect Viewport
    {
        get
        {
            var view = model.Range;
            if (view.Extent <= 0)
            {
                return default;
            }
            var width = Math.Min(Bounds.Width, Math.Max(MINIMUM_WIDTH, Bounds.Width * view.Span / view.Extent));
            var left = view.MaximumStart > 0 ? view.Start / view.MaximumStart * (Bounds.Width - width) : 0;
            return new(left, 0, width, Bounds.Height);
        }
    }

    public override void Render(DrawingContext context)
    {
        var box = Viewport;
        if (box.Width < 10 || box.Height < 8)
        {
            return;
        }
        context.FillRectangle(shade, new(0, 0, box.Left, box.Height));
        context.FillRectangle(shade, new(box.Right, 0, Math.Max(0, Bounds.Width - box.Right), box.Height));
        context.DrawRectangle(highlight, border, box.Deflate(.5), 2, 2);
        Handle(box.Left);
        Handle(box.Right - 5);
        if (model.Range.Duration > 0)
        {
            var x = Math.Max(1, model.Position / model.Range.Extent * Bounds.Width);
            context.DrawLine(TimelinePaint.Playhead, new(x, 0), new(x, box.Height));
        }

        void Handle(double left)
        {
            context.FillRectangle(TimelinePaint.Accent, new(left, 0, 5, box.Height), 2);
            context.DrawLine(grip, new(left + 2.5, 4), new(left + 2.5, box.Height - 4));
        }
    }
}
