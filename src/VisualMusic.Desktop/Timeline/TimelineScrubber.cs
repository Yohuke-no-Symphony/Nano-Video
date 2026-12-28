using Avalonia.Controls;
using Avalonia.Input;

namespace VisualMusic.Desktop.Timeline;

internal abstract class TimelineScrubber(PlaybackViewModel model) : Control
{
    protected TimelineRange Range => model.Range.Duration > 0 ? model.Range : model.Editor.Range;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Range.Duration <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        e.Pointer.Capture(this);
        model.BeginScrub();
        Move(e);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.Pointer.Captured == this)
        {
            Move(e);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured == this)
        {
            Move(e);
            e.Pointer.Capture(null);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        model.EndScrub();
        base.OnPointerCaptureLost(e);
    }

    private void Move(PointerEventArgs e)
    {
        model.Seek(Range.At(e.GetPosition(this).X / Math.Max(1, Bounds.Width)));
        e.Handled = true;
    }
}
