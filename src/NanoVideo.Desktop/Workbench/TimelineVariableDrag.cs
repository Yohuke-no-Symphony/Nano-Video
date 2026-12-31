using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Workbench;

internal static class TimelineVariableDrag
{
    internal static DataFormat<TimelineVariable> Format { get; } =
        DataFormat.CreateInProcessFormat<TimelineVariable>("NanoVideo.TimelineVariable");
    private static readonly DataFormat<string> label =
        DataFormat.CreateStringApplicationFormat("NanoVideo.TimelineVariable.Label");

    internal static void Source(Control handle, TimelineVariable variable)
    {
        PointerPressedEventArgs? press = null;
        var origin = default(Point);
        handle.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed)
            {
                origin = e.GetPosition(handle);
                press = e;
            }
        }, RoutingStrategies.Tunnel);
        handle.PointerReleased += (_, _) => press = null;
        handle.PointerCaptureLost += (_, _) => press = null;
        handle.PointerMoved += async (_, e) =>
        {
            if (press is not { } start || !e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed ||
                ((Vector)(e.GetPosition(handle) - origin)).Length < 4)
            {
                return;
            }
            press = null;
            e.Pointer.Capture(null);
            using var data = new DataTransfer();
            var item = DataTransferItem.Create(Format, variable);
            item.Set(label, variable.Name);
            data.Add(item);
            await DragDrop.DoDragDropAsync(start, data, DragDropEffects.Copy | DragDropEffects.Move);
        };
    }

    internal static void Target(Control target, DragDropEffects effect, Func<TimelineVariable, bool> accepts,
        Action<TimelineVariable, bool> apply)
    {
        DragDrop.SetAllowDrop(target, true);
        target.AddHandler(DragDrop.DragOverEvent, Drag, RoutingStrategies.Bubble, true);
        target.AddHandler(DragDrop.DropEvent, Drag, RoutingStrategies.Bubble, true);
        target.AddHandler(DragDrop.DragLeaveEvent, (_, _) => target.Classes.Remove("variableDrop"),
            RoutingStrategies.Bubble, true);

        void Drag(object? sender, DragEventArgs e)
        {
            if (e.DataTransfer.TryGetValue(Format) is not { } variable)
            {
                return;
            }
            e.Handled = true;
            var allowed = target.IsEffectivelyEnabled && accepts(variable);
            e.DragEffects = allowed ? effect : DragDropEffects.None;
            var drop = e.RoutedEvent == DragDrop.DropEvent;
            target.Classes.Set("variableDrop", allowed && !drop);
            if (allowed && drop)
            {
                apply(variable, e.GetPosition(target).Y > target.Bounds.Height / 2);
            }
        }
    }
}
