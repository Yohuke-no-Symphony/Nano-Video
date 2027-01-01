using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigCanvas : Control
{
    private readonly RigRenderer renderer = new();
    private RigEditorViewModel? model;
    private IPointer? pointer;
    private bool pivot;
    private Vector offset;
    private Point? cursor;
    private readonly ConditionalWeakTable<RigMesh, StreamGeometry> wireframes = new();

    public RigCanvas()
    {
        WorkbenchTheme.Watch(this);
        Focusable = true;
        ResourcesChanged += (_, _) => InvalidateVisual();
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        ClipToBounds = true;
        PointerExited += (_, _) =>
        {
            if (cursor.HasValue)
            {
                cursor = null;
                InvalidateVisual();
            }
        };
        ViewportPan.Attach(this, _ =>
        {
            if (pointer is not null || model is null || Scale <= 0)
            {
                return null;
            }
            var initial = offset;
            return delta =>
            {
                offset = initial + delta;
                cursor = null;
                InvalidateVisual();
            };
        });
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
        var palette = new WorkbenchPalette(this);
        var border = new Pen(palette.Muted, 1);
        var line = new Pen(palette.Accent, 1.5);
        context.DrawRectangle(null, border, area);
        if (vm.Binding is { } binding && vm.Frame is { } pose)
        {
            if (vm.DrawArtwork)
            {
                var scale = (float)Scale;
                // Keep each recording independent of future draft changes and texture lifetimes.
                using var recorder = new SKPictureRecorder();
                var source = SKRect.Create(asset.Width, asset.Height);
                renderer.Draw(recorder.BeginRecording(source), source, binding, vm.VisibleFrame(pose), vm.Textures);
                var picture = recorder.EndRecording();
                context.Custom(new RigPicture(new(Bounds.Size), picture, area.TopLeft, scale));
            }
            if (vm.Wireframe)
            {
                using var transform = context.PushTransform(Transform);
                using var opacity = context.PushOpacity(.45);
                var reference = new Pen(Brushes.DeepSkyBlue, .75 / Scale);
                foreach (var layer in asset.Slots)
                {
                    if (layer.Id != vm.Slot?.Id && vm.ShowLayer(layer.Id) && pose.Opacity(layer) > 0)
                    {
                        context.DrawGeometry(null, reference, Wireframe(vm, layer.Mesh));
                    }
                }
            }
            if (!vm.MeshMode && !vm.WeightMode)
            {
                foreach (var bone in asset.Bones)
                {
                    if (!vm.ShowBone(bone.Id))
                    {
                        continue;
                    }
                    var joint = pose.Joints[bone.Id];
                    var origin = Screen(joint.Origin);
                    var tip = Screen(joint.Transform(new(bone.Length, 0)));
                    var active = vm.SelectedBones.Contains(bone.Id);
                    context.DrawLine(new Pen(palette.Background, active ? 5 : 3), origin, tip);
                    context.DrawLine(active ? line : new Pen(palette.Text, 1), origin, tip);
                    context.DrawEllipse(active ? palette.Accent : palette.Text, border, origin, 5, 5);
                    context.DrawEllipse(palette.Background, line, tip, 3, 3);
                }
                foreach (var ik in asset.Constraints)
                {
                    if (!vm.ShowBone(ik.BoneId))
                    {
                        continue;
                    }
                    var point = Screen(pose.Values[RigChannels.Target(ik.Id)].Vector);
                    context.DrawRectangle(pose.Unreachable.Contains(ik.Id) ? Brushes.OrangeRed : Brushes.Gold,
                        border, new Rect(point.X - 5, point.Y - 5, 10, 10));
                }
            }
        }
        if (vm.ShowDiagnostics || vm.ShowInfluence || vm.WeightMode && vm.Heatmap)
        {
            DrawDiagnostics(context, vm);
        }
        if (vm.Slot is { } slot && vm.ShowLayer(slot.Id) && (vm.MeshMode || vm.WeightMode || vm.Wireframe))
        {
            var vertices = slot.Mesh.Vertices;
            if (vm.Wireframe)
            {
                using var transform = context.PushTransform(Transform);
                context.DrawGeometry(null, new Pen(Brushes.DeepSkyBlue, .75 / Scale), Wireframe(vm, slot.Mesh));
            }
            if (vm.WeightMode || vm.MeshMode)
            {
                var transform = Transform;
                var points = vertices.Select(v => transform.Transform(new(v.Position.X, v.Position.Y))).ToArray();
                var size = points.Length == 0 ? 0 :
                    Math.Sqrt((points.Max(p => p.X) - points.Min(p => p.X)) *
                        (points.Max(p => p.Y) - points.Min(p => p.Y)) / points.Length);
                var radius = Math.Clamp(size * .24, 1.25, 4);
                for (var i = 0; i < points.Length; i++)
                {
                    var weight = vertices[i].Weights.FirstOrDefault(w => w.BoneId == vm.Bone.Id).Weight;
                    var hot = (byte)Math.Clamp(weight * 255, 0, 255);
                    IBrush color = vm.WeightMode ? new SolidColorBrush(Color.FromRgb(hot, 60, (byte)(255 - hot))) : Brushes.White;
                    var r = i == vm.VertexIndex ? 5 : radius;
                    context.DrawEllipse(color, i == vm.VertexIndex ? line : border, points[i], r, r);
                }
                if (vm.WeightMode && cursor is { } point)
                {
                    context.DrawEllipse(null, line, point, vm.BrushRadius * Scale, vm.BrushRadius * Scale);
                }
            }
        }
    }

    private StreamGeometry Wireframe(RigEditorViewModel vm, RigMesh mesh)
    {
        if (vm.TestMode && vm.Binding is { } binding && vm.Frame is { } frame)
        {
            return BuildWireframe(mesh, v => binding.Skin(v, frame));
        }
        return wireframes.GetValue(mesh, static m => BuildWireframe(m, static v => v.Position));
    }

    private static StreamGeometry BuildWireframe(RigMesh mesh, Func<RigVertex, Vector2> position)
    {
        var points = mesh.Vertices.Select(v =>
        {
            var point = position(v);
            return new Point(point.X, point.Y);
        }).ToArray();
        var lines = new StreamGeometry();
        using var path = lines.Open();
        var indices = mesh.Indices;
        HashSet<(int, int)> drawn = [];
        for (var i = 0; i + 2 < indices.Length; i += 3)
        {
            for (var j = 0; j < 3; j++)
            {
                var a = indices[i + j];
                var b = indices[i + (j + 1) % 3];
                if ((uint)a < points.Length && (uint)b < points.Length && drawn.Add(a < b ? (a, b) : (b, a)))
                {
                    path.BeginFigure(points[a], false);
                    path.LineTo(points[b]);
                    path.EndFigure(false);
                }
            }
        }
        return lines;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (model is not { } vm || pointer is not null || Scale <= 0)
        {
            return;
        }
        var state = e.GetCurrentPoint(this);
        var point = state.Position;
        if (!state.Properties.IsLeftButtonPressed)
        {
            return;
        }
        Focus();
        e.Handled = true;
        if (vm.MeshMode || vm.WeightMode)
        {
            if (vm.Slot is not { } slot || !vm.LayerEditable || !vm.ShowLayer(slot.Id) || slot.Mesh.Vertices.Length == 0)
            {
                return;
            }
            var nearest = Enumerable.Range(0, slot.Mesh.Vertices.Length)
                .Select(i => (Index: i, Distance: ((Vector)(Screen(slot.Mesh.Vertices[i].Position) - point)).Length))
                .MinBy(item => item.Distance);
            if (vm.MeshMode && vm.MeshTool != RigMeshTool.Insert && nearest.Distance > 14)
            {
                return;
            }
            vm.VertexIndex = nearest.Index;
            if (vm.MeshMode && vm.MeshTool != RigMeshTool.Move)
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
                var a = vm.ConstraintMode || vm.BoneMode && vm.TransformTool is 2 or 3
                    ? double.PositiveInfinity : ((Vector)(origin - point)).Length;
                var z = vm.ConstraintMode && ik is null || vm.BoneMode && vm.TransformTool == 1
                    ? double.PositiveInfinity : ((Vector)(tip - point)).Length;
                if (!vm.ShowBone(b.Id) || vm.ProtectedItems.Contains(b.Id))
                {
                    a = z = double.PositiveInfinity;
                }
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
        if (vm.WeightMode)
        {
            vm.Paint(Local(point));
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        var point = e.GetPosition(this);
        if (model is { WeightMode: true })
        {
            cursor = point;
            InvalidateVisual();
        }
        if (pointer == e.Pointer)
        {
            model?.MoveHandle(Local(point), pivot);
            e.Handled = true;
        }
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
        if (e.Key == Key.Home)
        {
            ResetView();
            e.Handled = true;
        }
    }

    public void ResetView()
    {
        if (model is { } vm)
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
