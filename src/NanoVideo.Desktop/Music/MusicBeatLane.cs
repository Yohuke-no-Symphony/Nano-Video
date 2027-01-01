using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Music;

internal sealed class MusicBeatLane : Control
{
    private static Pen BeatLinePen => WorkbenchTheme.Stroke("WorkbenchListOutline");
    private static Pen FirstLinePen => WorkbenchTheme.Stroke("WorkbenchWarning", 2);
    private static Pen SelectedLinePen => WorkbenchTheme.Stroke("WorkbenchText", 1.5);
    private static Pen PlayheadPen => WorkbenchTheme.Stroke("WorkbenchPlayhead", 1.5);
    private double? pressed;
    private int index = -1;
    private BeatMap? preview;
    private double? destination;

    public MusicBeatLane()
    {
        WorkbenchTheme.Watch(this);
        ClipToBounds = true;
        Focusable = true;
        ViewportPan.Attach(this, _ =>
        {
            if (pressed is not null || Model is not { CanEdit: true } model)
            {
                return null;
            }
            var initial = model.Range;
            return delta => model.SetRange(initial.PanPixels(delta.X, Bounds.Width));
        });
    }

    private MusicEditorViewModel? Model => DataContext as MusicEditorViewModel;

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (Model is not { } model || model.Range.Span <= 0 || Bounds.Width <= 0)
        {
            return;
        }
        var range = model.Range;
        var width = Bounds.Width;
        var height = Bounds.Height;
        var marks = preview ?? model.Beats;
        if (model.Manual)
        {
            var step = TimelineRuler.Step(range, width);
            var last = (long)Math.Floor((range.Start + range.Span) / step);
            for (var i = (long)Math.Ceiling(range.Start / step); i <= last; i++)
            {
                var x = range.Pixel(i * step, width);
                var time = TimelineRange.Format(i * step, step < 1, step < .001);
                TimelinePaint.Label(context, time, x + 4, 9, Math.Min(width - x, width * step / range.Span), TimelinePaint.Muted, 10);
                context.DrawLine(TimelinePaint.Connector, new(x, 18), new(x, height));
            }
            var cursor = range.Pixel(model.Position, width);
            context.DrawLine(PlayheadPen, new(cursor, 0), new(cursor, height));
        }
        var begin = Array.BinarySearch(marks.Points, range.Start);
        var previous = double.NegativeInfinity;
        for (var i = begin < 0 ? ~begin : begin; i < marks.Points.Length; i++)
        {
            var time = marks.Points[i];
            var x = range.Pixel(time, width);
            if (x > width)
            {
                break;
            }
            var active = time == (destination ?? model.Position);
            if (x - previous < 3 && !active)
            {
                continue;
            }
            var pen = active ? SelectedLinePen : i == 0 ? FirstLinePen : BeatLinePen;
            context.DrawLine(pen, new(x, 20), new(x, height));
            context.FillRectangle(pen.Brush!, new(x - 3, 20, 6, 8), 2);
            if (x - previous > 34 && width - x > 23)
            {
                TimelinePaint.Label(context, (i + 1).ToString(), x + 5, 28, 34, pen.Brush!, 10);
            }
            previous = x;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Model is not { CanEdit: true } model || Bounds.Width <= 0)
        {
            return;
        }
        var buttons = e.GetCurrentPoint(this).Properties;
        var x = e.GetPosition(this).X;
        var range = model.Range;
        var time = range.At(x / Bounds.Width);
        var hit = Hit(model.Beats, time, 6 * range.Span / Bounds.Width);
        Focus();
        if (buttons.IsRightButtonPressed && hit >= 0)
        {
            model.Seek(model.Beats.Points[hit]);
            model.RemoveBeat();
        }
        else if (buttons.IsLeftButtonPressed)
        {
            model.Seek(hit < 0 ? time : model.Beats.Points[hit]);
            if (hit < 0 && e.ClickCount >= 2)
            {
                model.AddBeat();
            }
            else
            {
                pressed = x;
                index = hit;
                e.Pointer.Capture(this);
            }
        }
        e.Handled = true;
    }

    private static int Hit(BeatMap map, VideoTime time, VideoTime tolerance)
    {
        var found = Array.BinarySearch(map.Points, time);
        if (found >= 0)
        {
            return found;
        }
        var next = ~found;
        var nearest = next > 0 && (next == map.Points.Length || time - map.Points[next - 1] < map.Points[next] - time)
            ? next - 1 : next;
        return nearest < map.Points.Length && Math.Abs(map.Points[nearest] - time) <= tolerance ? nearest : -1;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (Model is not { CanEdit: true } model || pressed is not { } start || Bounds.Width <= 0)
        {
            return;
        }
        var x = e.GetPosition(this).X;
        var time = model.Range.At(x / Bounds.Width);
        if (index < 0)
        {
            model.Seek(time);
        }
        else if (destination.HasValue || Math.Abs(x - start) > 1)
        {
            destination = Math.Min(Math.BitDecrement(model.Duration), time);
            preview = model.PreviewMove(index, destination.Value);
            InvalidateVisual();
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (destination is { } time && Model is { CanEdit: true } model)
        {
            model.MoveBeat(index, time);
        }
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        pressed = null;
        index = -1;
        destination = null;
        preview = null;
        InvalidateVisual();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (Model is not { CanEdit: true } model || Bounds.Width <= 0 || pressed != null)
        {
            return;
        }
        var range = model.Range;
        var horizontal = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y);
        var anchor = range.At(e.GetPosition(this).X / Bounds.Width);
        model.SetRange(horizontal || e.KeyModifiers.HasFlag(KeyModifiers.Shift)
            ? range.Pan(-(horizontal ? e.Delta.X : e.Delta.Y) * range.Span / 8)
            : range.Zoom(Math.Pow(1.4, e.Delta.Y), anchor));
        e.Handled = true;
    }
}
