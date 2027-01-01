using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelineMinimap : Decorator
{
    private const double HANDLE_WIDTH = 6;
    private static IBrush SurfaceBrush => WorkbenchTheme.Brush("WorkbenchBackground");
    private static IBrush TailBrush => WorkbenchTheme.Brush("WorkbenchField");
    private static readonly Cursor resize = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor move = new(StandardCursorType.Hand);
    private readonly PlaybackViewModel model;
    private readonly TimelineMinimapThumb thumb;
    private TimelineSequence? sequence;
    private double origin;
    private TimelineRange view;
    private TimelineGesture gesture;
    private TimelineRange initial;
    private IPointer? pointer;
    private double pressX;
    private double travel;

    public TimelineMinimap(PlaybackViewModel model)
    {
        WorkbenchTheme.Watch(this);
        this.model = model;
        ClipToBounds = true;
        Child = thumb = new(model) { IsHitTestVisible = false };
        SizeChanged += (_, _) => CancelGesture();
    }

    public void Refresh()
    {
        var editor = model.Editor;
        var changed = !ReferenceEquals(sequence, editor.Sequence) || origin != editor.Origin ||
            view.Duration != model.Range.Duration || view.ContentDuration != model.Range.ContentDuration;
        if (changed)
        {
            CancelGesture();
            sequence = editor.Sequence;
            origin = editor.Origin;
        }
        if (changed || view.Span != model.Range.Span)
        {
            InvalidateVisual();
        }
        view = model.Range;
        RefreshPosition();
    }

    public void RefreshPosition() => thumb.InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(SurfaceBrush, new(Bounds.Size));
        if (sequence is null || view.Extent <= 0 || Bounds.Width <= 0)
        {
            return;
        }
        var scale = Bounds.Width / view.Extent;
        var end = view.ContentDuration * scale;
        context.FillRectangle(TailBrush, new(end, 0, Bounds.Width - end, Bounds.Height));
        context.DrawLine(TimelinePaint.Edge, new(end, 0), new(end, Bounds.Height));
        var tracks = sequence.Tracks;
        var band = Math.Max(0, Bounds.Height - 6) / Math.Max(1, tracks.Length);
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            var top = 3 + band * i;
            var right = 0d;
            foreach (var clip in track.Clips)
            {
                var x = (clip.Start - origin) * scale;
                if (x >= Bounds.Width)
                {
                    break;
                }
                var finish = Math.Min(Bounds.Width, (clip.End - origin) * scale);
                if (finish <= right)
                {
                    continue;
                }
                var left = Math.Max(right, x);
                right = Math.Max(left + 1, finish);
                var color = TimelineDrawing.Tint(clip.Kind);
                context.FillRectangle(color, new(left, top, Math.Max(1, right - left - 1), band * .8));
            }
        }
    }

    private TimelineGesture Hit(double x)
    {
        var box = thumb.Viewport;
        if (Math.Abs(x - box.Left) <= HANDLE_WIDTH)
        {
            return TimelineGesture.Left;
        }
        return Math.Abs(x - box.Right) <= HANDLE_WIDTH ? TimelineGesture.Right : TimelineGesture.Move;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var buttons = e.GetCurrentPoint(this).Properties;
        if (pointer is not null || !(buttons.IsLeftButtonPressed || buttons.IsMiddleButtonPressed) || view.ContentDuration <= 0)
        {
            return;
        }
        var box = thumb.Viewport;
        travel = Bounds.Width - box.Width;
        if (travel <= 0)
        {
            return;
        }
        pressX = e.GetPosition(this).X;
        gesture = buttons.IsMiddleButtonPressed ? TimelineGesture.Move : Hit(pressX);
        if (buttons.IsLeftButtonPressed && gesture == TimelineGesture.Move && (pressX < box.Left || pressX > box.Right))
        {
            model.Range = view.MoveTo(pressX / Bounds.Width * view.Extent - view.Span / 2);
        }
        initial = model.Range;
        pointer = e.Pointer;
        pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var x = e.GetPosition(this).X;
        if (pointer is null)
        {
            Cursor = Hit(x) == TimelineGesture.Move ? move : resize;
        }
        else if (pointer == e.Pointer)
        {
            var delta = x - pressX;
            model.Range = gesture == TimelineGesture.Move
                ? initial.Pan(delta / travel * initial.MaximumStart)
                : initial.ResizeEdge(gesture == TimelineGesture.Left, delta / Bounds.Width);
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (pointer == e.Pointer)
        {
            CancelGesture();
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        pointer = null;
        base.OnPointerCaptureLost(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        CancelGesture();
        base.OnDetachedFromVisualTree(e);
    }

    private void CancelGesture()
    {
        var captured = pointer;
        pointer = null;
        if (captured?.Captured == this)
        {
            captured.Capture(null);
        }
    }
}
