using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using SkiaSharp;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigAnimatorPreview : Decorator
{
    private readonly RigRenderer renderer = new();
    private IRigPreview? model;

    public RigAnimatorPreview()
    {
        WorkbenchTheme.Watch(this);
        ClipToBounds = Focusable = true;
        ViewportPan.Attach(this, _ =>
        {
            if (model is not { } vm)
            {
                return null;
            }
            var initial = vm.PreviewOffset;
            return delta =>
            {
                vm.PreviewOffset = initial + delta;
                RefreshView();
            };
        });
        DataContextChanged += (_, _) =>
        {
            if (model is not null)
            {
                model.Redraw -= InvalidateVisual;
            }
            model = DataContext as IRigPreview;
            if (model is not null)
            {
                model.Redraw += InvalidateVisual;
            }
            InvalidateVisual();
        };
    }

    private void RefreshView()
    {
        InvalidateVisual();
        Child?.InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (model is { } vm && vm.PreviewMatrix(Bounds.Size) is { M11: > 0 } matrix)
        {
            var point = e.GetPosition(this);
            var local = matrix.Invert().Transform(point);
            vm.PreviewZoom = Math.Clamp(vm.PreviewZoom * Math.Pow(1.15, e.Delta.Y), .1, 32);
            vm.PreviewOffset += point - vm.PreviewMatrix(Bounds.Size).Transform(local);
            RefreshView();
            e.Handled = true;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Home && model is { } vm)
        {
            vm.PreviewZoom = 1;
            vm.PreviewOffset = default;
            RefreshView();
            e.Handled = true;
        }
    }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (model is not { IsDisposed: false, Binding: { } binding, Frame: { } frame } vm)
        {
            return;
        }
        var asset = binding.Asset;
        var matrix = vm.PreviewMatrix(Bounds.Size);
        var scale = (float)matrix.M11;
        if (scale <= 0)
        {
            return;
        }
        var origin = matrix.Transform(default);
        Point Screen(Vector2 value) => matrix.Transform(new(value.X, value.Y));
        var area = new Rect(origin, Screen(new(asset.Width, asset.Height)));
        var palette = new WorkbenchPalette(this);
        context.DrawRectangle(null, new Pen(Classes.Contains("rigDrop") ? palette.Accent : palette.Border, 1), area);
        var missing = asset.Slots.Any(slot => frame.Opacity(slot) > 0 && !vm.Textures.ContainsKey(frame.Image(slot)));
        if (!missing && asset.Slots.Length > 0)
        {
            using var recorder = new SKPictureRecorder();
            var rect = SKRect.Create(asset.Width, asset.Height);
            renderer.Draw(recorder.BeginRecording(rect), rect, binding, frame, vm.Textures);
            context.Custom(new RigPicture(new(Bounds.Size), recorder.EndRecording(), origin, scale));
        }
        if (vm.Skeleton || missing || asset.Slots.Length == 0 || vm.ShowMask && vm.HasMask)
        {
            var outline = new Pen(palette.Background, 4);
            foreach (var bone in asset.Bones)
            {
                var masked = vm.ShowMask && vm.HasMask;
                var weight = masked ? vm.BoneWeight(bone.Id) : 1;
                var bonePen = new Pen(weight > 0 ? palette.Accent : palette.Muted, 1 + weight * 2);
                var radius = masked && bone.Id == vm.HighlightedBone ? 6 : 3;
                var joint = frame.Joints[bone.Id];
                var start = Screen(joint.Origin);
                var end = Screen(joint.Transform(new(bone.Length, 0)));
                context.DrawLine(outline, start, end);
                context.DrawLine(bonePen, start, end);
                context.DrawEllipse(palette.Text, bonePen, start, radius, radius);
            }
        }
    }
}
