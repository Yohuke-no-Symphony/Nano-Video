using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigActionHandles : Control
{
    private RigAnimatorViewModel? model;
    private RigHandles? origin;
    private IPointer? pointer;
    private string? channel;

    public RigActionHandles()
    {
        ClipToBounds = true;
        Focusable = true;
        DataContextChanged += (_, _) =>
        {
            pointer?.Capture(null);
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
        DetachedFromVisualTree += (_, _) => pointer?.Capture(null);
    }

    private RigHandles? Handles => model?.ActionHandles(Bounds.Size);

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (Handles is not { } handles)
        {
            return;
        }
        handles.Draw(context);
        foreach (var (id, joint) in handles.Frame.Joints)
        {
            var screen = handles.Matrix.Transform(new Point(joint.Origin.X, joint.Origin.Y));
            context.DrawEllipse(model?.PreviewChannel == RigChannels.Position(id) ? TimelinePaint.Accent : TimelinePaint.Neutral,
                TimelinePaint.Edge, screen, 4, 4);
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (model is not { Recording: true } vm || Handles is not { } handles || pointer is not null ||
            !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        channel = handles.Hit(e.GetPosition(this), vm.PreviewChannel, includeOrigins: true,
            preferOrigins: e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        if (channel is null || vm.SourceChannel(channel) is not { } sourceChannel)
        {
            return;
        }
        Focus();
        vm.SelectChannel(sourceChannel);
        vm.BeginPoseEdit();
        origin = handles;
        pointer = e.Pointer;
        pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (pointer != e.Pointer || origin is null || channel is null || model is not { } vm)
        {
            return;
        }
        if (Handles?.Playback != origin.Playback || vm.PreviewChannel != channel)
        {
            e.Pointer.Capture(null);
            return;
        }
        var value = origin.Drag(channel, e.GetPosition(this));
        if (channel.EndsWith(".Position", StringComparison.Ordinal))
        {
            var bone = origin.Playback.Binding.Asset.Bones.First(b => b.Id == RigChannels.Id(channel));
            var parent = bone.ParentId is { } id ? origin.Frame.Joints[id] : default;
            value = parent.Inverse(value.Vector) - bone.Position;
        }
        vm.KeyX = value.X;
        if (vm.IsVector)
        {
            vm.KeyY = value.Y;
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer == e.Pointer)
        {
            var cancel = Handles?.Playback != origin?.Playback || model?.PreviewChannel != channel;
            pointer = null;
            origin = null;
            e.Pointer.Capture(null);
            model?.FinishPoseEdit(cancel);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (pointer is not null)
        {
            pointer = null;
            origin = null;
            model?.FinishPoseEdit(true);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && pointer is not null)
        {
            pointer.Capture(null);
            e.Handled = true;
        }
    }
}
