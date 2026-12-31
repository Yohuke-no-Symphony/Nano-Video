using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigCanvas : Control
{
    private readonly RigRenderer renderer = new();
    private RigEditorViewModel? model;
    private IPointer? pointer;
    private bool pivot;
    private bool pan;
    private Vector offset;
    private Point anchor;
    private Point? cursor;

    public RigCanvas()
    {
        Focusable = true;
        ClipToBounds = true;
        DataContextChanged += (_, _) =>
        {
            if (model is not null)
            {
                model.Redraw -= InvalidateVisual;
            }
            model = DataContext as RigEditorViewModel;
            if (model is not null)
            {
                model.Redraw += InvalidateVisual;
            }
            InvalidateVisual();
        };
        DetachedFromVisualTree += (_, _) => pointer?.Capture(null);
    }

    private double Scale => model is null ? 1 : model.Zoom *
        Math.Min((Bounds.Width - 20) / model.Draft.Width, (Bounds.Height - 20) / model.Draft.Height);

    private Matrix Transform => model is null ? Matrix.Identity :
        Matrix.CreateTranslation(-model.Draft.Width / 2d, -model.Draft.Height / 2d) *
        Matrix.CreateScale(Scale, Scale) * Matrix.CreateTranslation(offset.X + Bounds.Width / 2, offset.Y + Bounds.Height / 2);

    private Point Screen(Vector2 value) => Transform.Transform(new(value.X, value.Y));

    private Vector2 Local(Point point)
    {
        var p = Transform.Invert().Transform(point);
        return new(p.X, p.Y);
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (model is not { IsDisposed: false } vm || Scale <= 0)
        {
            return;
        }
        var asset = vm.Draft;
        var area = new Rect(Screen(default), Screen(new(asset.Width, asset.Height)));
        var border = new Pen(Brushes.Gray, 1);
        var line = new Pen(Brushes.Turquoise, 1.5);
        context.DrawRectangle(null, border, area);
        if (vm.Binding is { } binding && vm.Frame is { } pose)
        {
            if (vm.DrawArtwork)
            {
                var selected = vm.Isolate ? vm.Slot?.Id : null;
                var scale = (float)Scale;
                // Keep each recording independent of future draft changes and texture lifetimes.
                using var recorder = new SKPictureRecorder();
                var source = SKRect.Create(asset.Width, asset.Height);
                renderer.Draw(recorder.BeginRecording(source), source, binding, pose, vm.Textures, selected);
                var picture = recorder.EndRecording();
                context.Custom(new RigPicture(new(Bounds.Size), picture, area.TopLeft, scale));
            }
            if (!vm.MeshMode && !vm.WeightMode)
            {
                foreach (var bone in asset.Bones)
                {
                    var joint = pose.Joints[bone.Id];
                    var origin = Screen(joint.Origin);
                    var tip = Screen(joint.Transform(new(bone.Length, 0)));
                    var active = bone.Id == vm.Bone.Id;
                    context.DrawLine(new Pen(Brushes.Black, active ? 5 : 3), origin, tip);
                    context.DrawLine(active ? line : new Pen(Brushes.White, 1), origin, tip);
                    context.DrawEllipse(active ? Brushes.Turquoise : Brushes.White, border, origin, 5, 5);
                    context.DrawEllipse(Brushes.Black, line, tip, 3, 3);
                }
                foreach (var ik in asset.Constraints)
                {
                    var point = Screen(pose.Values[RigChannels.Target(ik.Id)].Vector);
                    context.DrawRectangle(pose.Unreachable.Contains(ik.Id) ? Brushes.OrangeRed : Brushes.Gold,
                        border, new Rect(point.X - 5, point.Y - 5, 10, 10));
                }
            }
        }
        if (vm.Slot is { } slot && (vm.MeshMode || vm.WeightMode || vm.Wireframe))
        {
            var vertices = slot.Mesh.Vertices;
            var points = vertices.Select(v => vm.Binding is { } b && vm.Frame is { } f && vm.TestMode
                ? Screen(b.Skin(v, f)) : Screen(v.Position)).ToArray();
            if (vm.Wireframe)
            {
                var edges = new Pen(Brushes.DeepSkyBlue, .75);
                var indices = slot.Mesh.Indices;
                for (var i = 0; i + 2 < indices.Length; i += 3)
                {
                    for (var j = 0; j < 3; j++)
                    {
                        var a = indices[i + j];
                        var b = indices[i + (j + 1) % 3];
                        if ((uint)a < points.Length && (uint)b < points.Length)
                        {
                            context.DrawLine(edges, points[a], points[b]);
                        }
                    }
                }
            }
            if (vm.WeightMode || vm.MeshMode)
            {
                for (var i = 0; i < points.Length; i++)
                {
                    var weight = vertices[i].Weights.FirstOrDefault(w => w.BoneId == vm.Bone.Id).Weight;
                    var hot = (byte)Math.Clamp(weight * 255, 0, 255);
                    IBrush color = vm.WeightMode ? new SolidColorBrush(Color.FromRgb(hot, 60, (byte)(255 - hot))) : Brushes.White;
                    var r = vm.WeightMode ? 6 : 4;
                    context.DrawEllipse(color, i == vm.VertexIndex ? line : border, points[i], r, r);
                }
                if (vm.WeightMode && cursor is { } point)
                {
                    context.DrawEllipse(null, line, point, vm.BrushRadius * Scale, vm.BrushRadius * Scale);
                }
            }
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (model is not { } vm || pointer is not null || Scale <= 0)
        {
            return;
        }
        var state = e.GetCurrentPoint(this);
        var point = state.Position;
        pan = state.Properties.IsMiddleButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Alt);
        if (!pan && !state.Properties.IsLeftButtonPressed)
        {
            return;
        }
        Focus();
        e.Handled = true;
        if (pan)
        {
            anchor = point - offset;
        }
        else if (vm.MeshMode || vm.WeightMode)
        {
            if (vm.Slot is not { } slot || slot.Mesh.Vertices.Length == 0)
            {
                return;
            }
            var nearest = Enumerable.Range(0, slot.Mesh.Vertices.Length)
                .Select(i => (Index: i, Distance: ((Vector)(Screen(slot.Mesh.Vertices[i].Position) - point)).Length))
                .MinBy(item => item.Distance);
            if (vm.MeshMode && !vm.InsertMode && nearest.Distance > 14)
            {
                return;
            }
            vm.VertexIndex = nearest.Index;
            if (vm.MeshMode && (vm.ConnectMode || vm.InsertMode))
            {
                vm.EditFace(Local(point));
                return;
            }
        }
        else if (vm.Frame is { } frame)
        {
            var candidates = vm.Draft.Bones.Select((b, i) =>
            {
                var joint = frame.Joints[b.Id];
                var origin = Screen(joint.Origin);
                var tip = Screen(joint.Transform(new(b.Length, 0)));
                var ik = vm.Draft.Constraints.FirstOrDefault(c => c.BoneId == b.Id);
                if (ik is not null && (vm.ConstraintMode || vm.TestMode))
                {
                    tip = Screen(frame.Values[RigChannels.Target(ik.Id)].Vector);
                }
                var a = vm.ConstraintMode ? double.PositiveInfinity : ((Vector)(origin - point)).Length;
                var z = vm.ConstraintMode && ik is null ? double.PositiveInfinity : ((Vector)(tip - point)).Length;
                return (Index: i, Distance: Math.Min(a, z), Pivot: a < z);
            }).OrderBy(c => c.Distance).ThenByDescending(c => c.Index == vm.BoneIndex).First();
            if (candidates.Distance > 14)
            {
                return;
            }
            vm.BoneIndex = candidates.Index;
            pivot = candidates.Pivot;
        }
        else
        {
            return;
        }
        vm.StartDrag();
        pointer = e.Pointer;
        pointer.Capture(this);
        if (vm.WeightMode && !pan)
        {
            vm.Paint(Local(point), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        cursor = e.GetPosition(this);
        if (pointer == e.Pointer)
        {
            if (pan)
            {
                offset = cursor.Value - anchor;
            }
            else
            {
                model?.MoveHandle(Local(cursor.Value), pivot, e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            }
            e.Handled = true;
        }
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (model is { } vm && Scale > 0)
        {
            var point = e.GetPosition(this);
            var local = Local(point);
            vm.Zoom = Math.Clamp(vm.Zoom * Math.Pow(1.15, e.Delta.Y), .1, 32);
            offset += point - Screen(local);
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer == e.Pointer)
        {
            model?.EndDrag(false);
            pointer = null;
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            pointer?.Capture(null);
        }
        if (e.Key == Key.Home && model is { } vm)
        {
            offset = default;
            vm.Zoom = 1;
            InvalidateVisual();
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (pointer is not null)
        {
            model?.EndDrag(true);
            pointer = null;
        }
    }
}
