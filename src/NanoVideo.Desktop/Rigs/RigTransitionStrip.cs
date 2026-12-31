using Avalonia;
using Avalonia.Input;
using Avalonia.Media;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigTransitionStrip : RigMotionCanvas
{
    private IPointer? pointer;
    private bool editing;
    private double press;
    private double original;
    private double Scale => Math.Max(1, Bounds.Width - 24) / Model!.Duration;
    private double X(double seconds) => 12 + seconds * Scale;

    protected override void DropAction(Guid id, Point point)
    {
        Model?.DropAction(id, new(200, Model.Layer?.States.Length * 100 ?? 0));
    }

    public override void Render(DrawingContext context)
    {
        var palette = Palette;
        context.FillRectangle(palette.Surface, new(Bounds.Size));
        if (Model?.Layer is not { } layer)
        {
            return;
        }
        var pen = new Pen(palette.Border);
        context.DrawLine(pen, new(12, 19), new(Bounds.Width - 12, 19));
        var ticks = Math.Max(1, (int)(Bounds.Width / 64));
        for (var i = 0; i <= ticks; i++)
        {
            var time = Model.Duration * i / ticks;
            context.DrawLine(pen, new(X(time), 13), new(X(time), 30));
            if (i < ticks)
            {
                Label(context, new(X(time), 7), $"{time:0.##}", palette.Muted, 58, 10);
            }
        }
        for (var i = 0; Model.IsTimed && i < layer.Transitions.Length; i++)
        {
            var edge = layer.Transitions[i];
            var active = Model.Transition?.From == edge.From && Model.Transition?.To == edge.To;
            var x = X(edge.At);
            var color = Model.TransitionIndex == i ? palette.Text : active ? palette.Accent : palette.Muted;
            context.DrawLine(new Pen(color, 2), new(x, 17), new(x, 29));
            context.DrawLine(new Pen(color, 3), new(x, 25), new(X(edge.At + edge.Fade), 25));
        }
        var head = X(Model.PreviewTime);
        context.DrawEllipse(palette.Accent, null, new(head, 19), 4, 4);
        context.DrawLine(new Pen(palette.Accent, 1.5), new(head, 0), new(head, Bounds.Height));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (pointer is not null || Model?.Layer is not { } layer || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        Focus();
        var point = e.GetPosition(this);
        press = point.X;
        pointer = e.Pointer;
        pointer.Capture(this);
        var nearest = layer.Transitions.MinBy(t => Math.Abs(X(t.At) - press));
        editing = Model.IsTimed && point.Y > 13 && nearest is not null && Math.Abs(X(nearest.At) - press) <= 6;
        if (editing)
        {
            Model.SelectEdge(Array.IndexOf(layer.Transitions, nearest));
            Model.BeginGesture();
            original = Model.At;
            Model.PreviewTime = original;
        }
        else
        {
            Model.PreviewTime = (press - 12) / Scale;
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (pointer == e.Pointer && Model is { } vm)
        {
            var x = e.GetPosition(this).X;
            if (editing)
            {
                var t = Math.Clamp(original + (x - press) / Scale, 0, Math.Max(0, vm.Duration - vm.Fade));
                vm.At = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? Math.Round(t / vm.FrameStep) * vm.FrameStep : t;
                vm.PreviewTime = vm.At;
            }
            else
            {
                vm.PreviewTime = (x - 12) / Scale;
            }
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            pointer?.Capture(null);
        }
        base.OnKeyDown(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer == e.Pointer)
        {
            pointer = null;
            if (editing)
            {
                Model?.EndGesture(Model.Frame is not null);
            }
            e.Pointer.Capture(null);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (pointer is not null && editing)
        {
            Model?.EndGesture(false);
        }
        pointer = null;
        base.OnPointerCaptureLost(e);
    }
}
