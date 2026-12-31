using Avalonia;
using Avalonia.Input;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigActionTimeline
{
    private IPointer? pointer;
    private Point origin;
    private Rect? marquee;
    private bool extending;
    private bool scrubbing;
    private RigActionKey? moved;
    private int dragAxis;
    private double shiftX;
    private double shiftY;
    private double delta;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (model is not { } vm || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || pointer is not null)
        {
            return;
        }
        Focus();
        e.Handled = true;
        origin = e.GetPosition(this);
        var row = firstRow + (int)((origin.Y - RULER) / RowHeight);
        var property = vm.ShowCurves ? vm.Channel : vm.ActionRows.ElementAtOrDefault(row);
        if (origin.X < Header)
        {
            if (property is not null && origin.Y > RULER)
            {
                vm.SelectChannel(property);
            }
            return;
        }
        extending = (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        if (origin.Y < RULER)
        {
            scrubbing = true;
            vm.PreviewTime = vm.SnapTime(Time(origin.X));
        }
        else if (markers.Where(m => ((Vector)(m.Point - origin)).Length <= 8)
            .OrderBy(m => ((Vector)(m.Point - origin)).Length).FirstOrDefault() is { Key.Property: not null } hit)
        {
            vm.SelectKeys([hit.Key], extending || vm.SelectedKeys.Contains(hit.Key), extending);
            if (!vm.SelectedKeys.Contains(hit.Key))
            {
                return;
            }
            moved = hit.Key;
            dragAxis = hit.Axis;
        }
        else if (e.ClickCount == 2)
        {
            if (property is not null)
            {
                vm.SelectChannel(property);
            }
            vm.PreviewTime = vm.SnapTime(Time(origin.X));
            vm.SetKey();
            return;
        }
        else
        {
            marquee = new Rect(origin, origin);
        }
        pointer = e.Pointer;
        pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (pointer != e.Pointer || model is not { } vm)
        {
            return;
        }
        e.Handled = true;
        var point = e.GetPosition(this);
        if (scrubbing)
        {
            vm.PreviewTime = vm.SnapTime(Time(point.X));
        }
        else if (moved is { } key)
        {
            var seconds = (point.X - origin.X) * range.Span / WidthForTime;
            delta = Math.Abs(point.X - origin.X) < 1 ? 0 : vm.SnapTime(key.Time + seconds) - key.Time;
            shiftY = dragAxis < 0 ? 0 : point.Y - origin.Y;
            delta = vm.PreviewMove(key, delta, dragAxis, -shiftY * unitsPerPixel);
            shiftX = range.Span > 0 ? delta * WidthForTime / range.Span : 0;
        }
        else
        {
            marquee = new Rect(origin, point).Normalize();
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer != e.Pointer || model is not { } vm)
        {
            return;
        }
        if (marquee is { } rect)
        {
            vm.SelectKeys(markers.Where(m => rect.Contains(m.Point)).Select(m => m.Key), extending);
        }
        else if (moved is not null)
        {
            vm.MoveKeys(delta, dragAxis, -shiftY * unitsPerPixel);
        }
        pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        pointer = null;
        marquee = null;
        scrubbing = false;
        if (moved is not null)
        {
            model?.EndMovePreview();
            moved = null;
        }
        shiftX = shiftY = delta = 0;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (model is not { } vm)
        {
            return;
        }
        var point = e.GetPosition(this);
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) || Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y))
        {
            range = range.Pan(-(e.Delta.X != 0 ? e.Delta.X : e.Delta.Y) * range.Span * .1);
        }
        else if (point.X < Header && !vm.ShowCurves)
        {
            firstRow = Math.Clamp(firstRow - Math.Sign(e.Delta.Y), 0, Math.Max(0, vm.ActionRows.Length - RowsVisible));
        }
        else
        {
            Zoom(Math.Pow(1.2, e.Delta.Y), Time(point.X));
        }
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (model is not { } vm)
        {
            return;
        }
        var command = (e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;
        switch (e.Key)
        {
            case Key.Escape:
                pointer?.Capture(null);
                break;
            case Key.Delete or Key.Back:
                vm.DeleteSelection();
                break;
            case Key.C when command:
                vm.CopyKeys();
                break;
            case Key.V when command:
                vm.PasteKeys();
                break;
            case Key.F:
                Fit();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
