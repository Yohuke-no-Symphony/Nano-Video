using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigAnimatorPreview : Control
{
    private readonly RigRenderer renderer = new();
    private RigAnimatorViewModel? model;

    public RigAnimatorPreview()
    {
        ClipToBounds = true;
        DataContextChanged += (_, _) =>
        {
            if (model is not null)
            {
                model.Redraw -= InvalidateVisual;
            }
            model = DataContext as RigAnimatorViewModel;
            if (model is not null)
            {
                model.Redraw += InvalidateVisual;
            }
            InvalidateVisual();
        };
    }

    public override void Render(DrawingContext context)
    {
        if (model is not { IsDisposed: false, Binding: { } binding, Frame: { } frame } vm)
        {
            return;
        }
        var asset = binding.Asset;
        var scale = (float)Math.Min((Bounds.Width - 8) / asset.Width, (Bounds.Height - 8) / asset.Height);
        if (scale <= 0)
        {
            return;
        }
        var origin = new Point((Bounds.Width - scale * asset.Width) / 2, (Bounds.Height - scale * asset.Height) / 2);
        Point Screen(Vector2 value) => new(origin.X + scale * value.X, origin.Y + scale * value.Y);
        var area = new Rect(origin, Screen(new(asset.Width, asset.Height)));
        context.DrawRectangle(null, new Pen(Brushes.Gray, 1), area);
        using var recorder = new SKPictureRecorder();
        var rect = SKRect.Create(asset.Width, asset.Height);
        renderer.Draw(recorder.BeginRecording(rect), rect, binding, frame, vm.Textures);
        context.Custom(new RigPicture(new(Bounds.Size), recorder.EndRecording(), origin, scale));
        if (vm.Skeleton || asset.Slots.Length == 0)
        {
            var outline = new Pen(Brushes.Black, 4);
            var bonePen = new Pen(Brushes.Turquoise, 2);
            foreach (var bone in asset.Bones)
            {
                var joint = frame.Joints[bone.Id];
                var start = Screen(joint.Origin);
                var end = Screen(joint.Transform(new(bone.Length, 0)));
                context.DrawLine(outline, start, end);
                context.DrawLine(bonePen, start, end);
                context.DrawEllipse(Brushes.White, bonePen, start, 3, 3);
            }
        }
    }
}
