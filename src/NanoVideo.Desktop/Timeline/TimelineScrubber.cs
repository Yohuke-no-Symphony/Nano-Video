using Avalonia.Controls;
using Avalonia.Input;

namespace NanoVideo.Desktop.Timeline;

internal abstract class TimelineScrubber : Control
{
    private readonly PlaybackViewModel model;
    private IPointer? pointer;

    protected TimelineScrubber(PlaybackViewModel model)
    {
        this.model = model;
        Focusable = true;
        model.Editor.InteractionCanceled += Finish;
        DetachedFromVisualTree += (_, _) => Finish();
    }

    protected TimelineRange Range => model.Editor.RulerRange;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (pointer is not null || Range.Duration <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        Focus();
        pointer = e.Pointer;
        pointer.Capture(this);
        model.BeginScrub();
        Move(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (pointer == e.Pointer)
        {
            Move(e);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer == e.Pointer)
        {
            Move(e);
            Finish();
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        Finish();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && pointer is not null)
        {
            Finish();
            e.Handled = true;
        }
        if (e.Key == Key.M)
        {
            model.Editor.AddMarker(NanoVideo.Core.Projects.MarkerKind.Point, model.Editor.Now);
            e.Handled = true;
        }
    }

    private void Finish()
    {
        if (pointer is not { } current)
        {
            return;
        }
        pointer = null;
        if (current.Captured == this)
        {
            current.Capture(null);
        }
        model.EndScrub();
    }

    private void Move(PointerEventArgs e)
    {
        model.Seek(Range.At(e.GetPosition(this).X / Math.Max(1, Bounds.Width)));
        e.Handled = true;
    }
}
