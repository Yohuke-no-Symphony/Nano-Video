using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed class MarkerStrip : Control
{
    private const double DRAG_THRESHOLD = 3;
    private const double FLAG_WIDTH = 12;
    private readonly TimelineEditorViewModel editor;
    private TimelineMarker? active;
    private TimelineMarker? preview;
    private double pressX;
    private int edge;
    private IPointer? pointer;

    public MarkerStrip(TimelineEditorViewModel editor)
    {
        WorkbenchTheme.Watch(this);
        this.editor = editor;
        Focusable = true;
        editor.InteractionCanceled += Cancel;
        DetachedFromVisualTree += (_, _) => Cancel();
    }

    private VideoTime Time(double x) => editor.Range.At(x / Math.Max(1, Bounds.Width));
    private double X(VideoTime time) => editor.Range.Pixel(time, Bounds.Width);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(WorkbenchTheme.Brush("WorkbenchBackground"), new(Bounds.Size));
        var markers = editor.Sequence.Markers;
        for (var i = 0; i < markers.Length; i++)
        {
            var marker = preview is not null && markers[i].Id == preview.Id ? preview : markers[i];
            var x = X(marker.Start);
            var right = marker.Kind == MarkerKind.Region ? X(marker.Start + marker.Duration) :
                i + 1 < markers.Length ? X(markers[i + 1].Start) : Bounds.Width;
            if (x > Bounds.Width || right < 0)
            {
                continue;
            }
            x = Math.Max(x, -FLAG_WIDTH);
            right = Math.Min(right, Bounds.Width + FLAG_WIDTH);
            var color = new SolidColorBrush(Color.FromUInt32(marker.Color));
            var selected = marker.Id == editor.Selection.MarkerId;
            if (marker.Kind == MarkerKind.Region && right > x)
            {
                using var opacity = context.PushOpacity(.32);
                context.FillRectangle(color, new(x, 1, right - x, 20), 3);
            }
            if (marker.Kind == MarkerKind.Point)
            {
                if (editor.Sequence.AlignmentMarkerId == marker.Id)
                {
                    context.DrawLine(new Pen(color, 1.5), new(x, 7), new(x, 20));
                    TimelinePaint.Diamond(context, new(x, 7), selected);
                }
                else
                {
                    context.DrawEllipse(color, selected ? TimelinePaint.Active : null, new Point(x, 11), 4, 4);
                }
            }
            else
            {
                context.DrawLine(new Pen(color, selected ? 4 : 2), new(x + 1, 1), new(x + 1, 21));
                context.FillRectangle(color, new(x, 1, Math.Clamp(right - x, 1, FLAG_WIDTH), 4), 1);
            }
            var start = Math.Max(x + 7, 3);
            TimelinePaint.Label(context, marker.Name, start, 12, Math.Min(Bounds.Width, right) - start - 5,
                selected ? TimelinePaint.Text : color, 11);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var buttons = e.GetCurrentPoint(this).Properties;
        if (pointer is not null || !buttons.IsLeftButtonPressed && !buttons.IsRightButtonPressed)
        {
            return;
        }
        var x = e.GetPosition(this).X;
        var t = Time(x);
        var clicked = editor.Sequence.Markers.OrderBy(m => Math.Abs(X(m.Start) - x))
            .FirstOrDefault(m => Math.Abs(x - X(m.Start)) < 6) ??
            editor.Sequence.Markers.LastOrDefault(m => m.Kind == MarkerKind.Region && t >= m.Start && x <= X(m.Start + m.Duration) + 4) ??
            editor.Sequence.Markers.LastOrDefault(m => x >= X(m.Start) && x < X(m.Start) + 75);
        Focus();
        if (e.GetCurrentPoint(this).Properties.IsRightButtonPressed)
        {
            var menu = TimelinePanel.MarkerMenu(editor, () => t);
            if (clicked is not null)
            {
                editor.Select(new(MarkerId: clicked.Id));
                menu.Items.Add(new Separator());
                if (clicked.Kind == MarkerKind.Chapter)
                {
                    menu.Items.Add(WorkbenchMenu.Item(editor.FollowingSelection ? "Check" : "Waveform",
                        UiLanguage.Get("BeatFollowMark"), editor.ToggleFollow));
                }
                menu.Items.Add(WorkbenchMenu.Item("Trash", UiLanguage.Get("SequenceDeleteMarker"), editor.Delete));
            }
            menu.ShowAt(this, true);
        }
        else if (clicked is not null)
        {
            editor.Select(new(MarkerId: clicked.Id));
            active = clicked;
            pressX = x;
            edge = clicked.Kind != MarkerKind.Region ? 0 : Math.Abs(x - X(clicked.Start)) < 5 ? -1 :
                Math.Abs(x - X(clicked.Start + clicked.Duration)) < 5 ? 1 : 0;
            pointer = e.Pointer;
            pointer.Capture(this);
        }
        else if (e.ClickCount == 2)
        {
            editor.AddMarker(MarkerKind.Point, t);
        }
        else
        {
            editor.ClearSelection();
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (pointer != e.Pointer || active is not { } marker)
        {
            return;
        }
        var x = e.GetPosition(this).X;
        if (Math.Abs(x - pressX) < DRAG_THRESHOLD)
        {
            if (preview is not null)
            {
                preview = null;
                InvalidateVisual();
            }
            return;
        }
        var delta = Time(x) - Time(pressX);
        var start = marker.Start;
        var end = start + marker.Duration;
        var snap = editor.SnapTime((edge == 1 ? end : start) + delta, 6 * editor.Range.Span / Bounds.Width,
            e.KeyModifiers.HasFlag(KeyModifiers.Alt), marker.Id);
        preview = edge switch
        {
            1 => marker with { Duration = Math.Max(editor.Frame, snap - start) },
            -1 => marker with { Start = Math.Min(snap, end - editor.Frame), Duration = Math.Max(editor.Frame, end - snap) },
            _ => marker with { Start = snap }
        };
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer != e.Pointer || active is not { } marker)
        {
            return;
        }
        var next = preview;
        Cancel();
        e.Handled = true;
        if (!editor.Sequence.Markers.Contains(marker))
        {
            return;
        }
        if (next is not null && next != marker)
        {
            editor.Commit(s => TimelineProperties.SetMarker(s, next));
        }
    }

    private void Cancel()
    {
        var current = pointer;
        pointer = null;
        active = preview = null;
        if (current?.Captured == this)
        {
            current.Capture(null);
        }
        InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        Cancel();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Cancel();
            e.Handled = true;
        }
        if (e.Key == Key.M)
        {
            editor.AddMarker(MarkerKind.Point, editor.Now);
            e.Handled = true;
        }
        if (e.Key is Key.Back or Key.Delete && editor.Selection.MarkerId.HasValue)
        {
            editor.Delete();
            e.Handled = true;
        }
    }
}
