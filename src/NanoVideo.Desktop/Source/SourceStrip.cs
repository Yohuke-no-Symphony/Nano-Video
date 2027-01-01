using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Source;

internal sealed class SourceStrip : Control
{
    private static IBrush RailBrush => WorkbenchTheme.Brush("WorkbenchBorder");
    private static IBrush HighlightBrush => WorkbenchTheme.Brush("WorkbenchListOutline");
    private int? handle;
    private SourcePreviewViewModel Model => (SourcePreviewViewModel)DataContext!;

    public SourceStrip()
    {
        WorkbenchTheme.Watch(this);
        Cursor = new(StandardCursorType.SizeWestEast);
    }

    private double WidthOfRange => Math.Max(1, Bounds.Width);
    private double X(double time) => Math.Clamp(WidthOfRange * time / Model.Duration, 1, WidthOfRange);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (DataContext is not SourcePreviewViewModel { Selection: { } selection } model || model.Duration <= 0)
        {
            return;
        }
        var y = Bounds.Height / 2;
        var start = X(selection.In);
        var end = X(selection.Out);
        context.FillRectangle(RailBrush, new(0, y - 3, WidthOfRange, 6), 2);
        context.FillRectangle(HighlightBrush, new(start, y - 3, end - start, 6));
        if (model.VisibleEnd - model.VisibleStart < model.Duration)
        {
            context.DrawLine(TimelinePaint.Edge, new(X(model.VisibleStart), y + 7), new(X(model.VisibleEnd), y + 7));
        }
        foreach (var (x, side) in new[] { (start, 1), (end, -1) })
        {
            context.DrawLine(TimelinePaint.Active, new(x, y - 6), new(x, y + 6));
            context.DrawLine(TimelinePaint.Active, new(x, y - 6), new(x + side * 4, y - 6));
        }
        var current = X(model.Position);
        context.DrawLine(TimelinePaint.Playhead, new(current, y - 8), new(current, y + 8));
        context.FillRectangle(TimelinePaint.Transition, new(current - 2.5, y - 9, 5, 4), 1);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Model.Selection is not { } selection || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        var point = e.GetPosition(this);
        var left = Math.Abs(X(selection.In) - point.X);
        var right = Math.Abs(X(selection.Out) - point.X);
        handle = point.Y <= Bounds.Height / 2 && Math.Min(left, right) <= 5 ? left < right ? -1 : 1 : 0;
        e.Pointer.Capture(this);
        Move(point);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (handle.HasValue)
        {
            Move(e.GetPosition(this));
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured == this)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        handle = null;
        (DataContext as SourcePreviewViewModel)?.EndScrub();
        base.OnPointerCaptureLost(e);
    }

    private void Move(Point point)
    {
        var time = Math.Clamp(point.X / WidthOfRange, 0, 1) * Model.Duration;
        Model.Scrub(time);
        if (handle == -1)
        {
            Model.MarkIn();
        }
        else if (handle == 1)
        {
            Model.MarkOut();
        }
    }
}
