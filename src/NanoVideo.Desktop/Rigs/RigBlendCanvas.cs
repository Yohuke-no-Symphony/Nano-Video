using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigBlendCanvas : RigMotionCanvas
{
    private IPointer? drag;
    private bool editing;
    private Vector2 min = new(0, 0);
    private Vector2 span = new(1, 1);
    private double WidthX => Math.Max(1, Bounds.Width - 36);
    private double HeightY => Math.Max(1, Bounds.Height - 32);
    private Point Screen(Vector2 point) => new(18 + (point.X - min.X) * WidthX / span.X,
        Model!.OneAxis ? Bounds.Height / 2 : 16 + (1 - (point.Y - min.Y) / span.Y) * HeightY);
    private Point Center(RigBlendChild child) => Screen(Model!.OneAxis ? new(child.Threshold, 0) : child.Position);

    protected override void DropAction(Guid id, Point point) => Model?.DropChild(id);

    public override void Render(DrawingContext context)
    {
        var palette = Palette;
        context.FillRectangle(palette.Background, new(Bounds.Size));
        if (Model?.Blend is not { } tree)
        {
            return;
        }
        var children = tree.Children;
        if (drag is null)
        {
            var points = children.Select(c => Model.OneAxis ? new Vector2(c.Threshold, 0) : c.Position).ToArray();
            min = new(Math.Min(0, points.Min(p => p.X)), Math.Min(0, points.Min(p => p.Y)));
            span = new(Math.Max(1, points.Max(p => p.X)) - min.X, Math.Max(1, points.Max(p => p.Y)) - min.Y);
        }
        var origin = Screen(default);
        var axis = new Pen(palette.Muted);
        context.DrawLine(axis, new(0, origin.Y), new(Bounds.Width, origin.Y));
        if (Model.TwoAxes)
        {
            context.DrawLine(axis, new(origin.X, 0), new(origin.X, Bounds.Height));
        }
        var weights = Model.Weights;
        for (var i = 0; i < children.Length; i++)
        {
            var point = Center(children[i]);
            context.DrawEllipse(palette.Surface, new Pen(i == Model.ChildIndex ? palette.Text : palette.Muted, 1.5),
                point, 7 + weights[i] * 4, 7 + weights[i] * 4);
            Label(context, point, (i + 1).ToString(), palette.Text, 26, 10);
        }
        var target = Screen(new(Model.PreviewValue(tree.ParameterX), Model.PreviewValue(tree.ParameterY)));
        context.DrawEllipse(null, new Pen(palette.Accent, 2), target, 14, 14);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (drag is not null || Model?.Blend is not { } tree || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        Focus();
        var point = e.GetPosition(this);
        var i = Array.FindIndex(tree.Children, c => (Center(c) - point) is { X: > -11 and < 11, Y: > -11 and < 11 });
        editing = i >= 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (editing)
        {
            Model.ChildIndex = i;
            Model.BeginGesture();
        }
        drag = e.Pointer;
        drag.Capture(this);
        if (!editing)
        {
            Move(point);
        }
        e.Handled = true;
    }

    private void Move(Point point)
    {
        var value = min + new Vector2((point.X - 18) / WidthX, 1 - (point.Y - 16) / HeightY) * span;
        if (editing)
        {
            Model?.MovePoint(value);
        }
        else
        {
            Model?.PreviewPoint(value);
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (drag == e.Pointer)
        {
            Move(e.GetPosition(this));
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (drag == e.Pointer)
        {
            drag = null;
            if (editing)
            {
                Model?.EndGesture(true);
            }
            e.Pointer.Capture(null);
            InvalidateVisual();
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (drag is not null && editing)
        {
            Model?.EndGesture(false);
        }
        drag = null;
        base.OnPointerCaptureLost(e);
    }
}
