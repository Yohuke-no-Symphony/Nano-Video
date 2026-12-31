using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ReorderList : ListBox
{
    private readonly DispatcherTimer scroll = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private IPointer? drag;
    private object? source;
    private int from;
    private int to;
    private Point position;
    private Border? marker;

    public ReorderList()
    {
        InitializeComponent();
        Focusable = true;
        AddHandler(PointerPressedEvent, Press, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, Key, RoutingStrategies.Tunnel);
        scroll.Tick += (_, _) =>
        {
            var direction = position.Y < 16 ? -1 : position.Y > Bounds.Height - 16 ? 1 : 0;
            if (direction != 0 && Scroll is ScrollViewer viewer)
            {
                viewer.Offset = viewer.Offset.WithY(viewer.Offset.Y + direction * 12);
                UpdateDrop();
            }
        };
    }

    protected override Type StyleKeyOverride => typeof(ListBox);
    public event Action<int, int>? Reordered;

    protected override void PrepareContainerForItemOverride(Control container, object? item, int index)
    {
        base.PrepareContainerForItemOverride(container, item, index);
        container.Classes.Add("reorderRow");
    }

    private void Key(object? sender, KeyEventArgs e)
    {
        if (drag is not null && e.Key == Avalonia.Input.Key.Escape)
        {
            Finish(false);
            e.Handled = true;
        }
        else if (drag is null && SelectedIndex >= 0 && e.KeyModifiers == KeyModifiers.Alt &&
            e.Key is Avalonia.Input.Key.Up or Avalonia.Input.Key.Down && e.Source is ListBoxItem or ReorderList)
        {
            var index = SelectedIndex + (e.Key == Avalonia.Input.Key.Up ? -1 : 1);
            if ((uint)index < ItemCount)
            {
                Reordered?.Invoke(SelectedIndex, index);
                ScrollIntoView(index);
            }
            e.Handled = true;
        }
    }

    private void Press(object? sender, PointerPressedEventArgs e)
    {
        if (drag is not null || e.Source is not Border { Name: "PART_Grip" } handle ||
            handle.FindAncestorOfType<ListBox>() != this || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed ||
            handle.FindAncestorOfType<ListBoxItem>() is not { } item)
        {
            return;
        }
        from = to = IndexFromContainer(item);
        if ((uint)from >= ItemCount)
        {
            return;
        }
        source = Items[from];
        e.Handled = true;
        if (!item.IsSelected)
        {
            SetCurrentValue(SelectedIndexProperty, from);
        }
        Focus();
        position = e.GetPosition(this);
        drag = e.Pointer;
        drag.Capture(this);
        scroll.Start();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (drag == e.Pointer)
        {
            position = e.GetPosition(this);
            UpdateDrop();
            e.Handled = true;
        }
    }

    private void UpdateDrop()
    {
        HideMarker();
        var distance = double.PositiveInfinity;
        to = from;
        foreach (var item in GetRealizedContainers())
        {
            if (item.TranslatePoint(default, this) is not { } origin)
            {
                continue;
            }
            var offset = position.Y - origin.Y - item.Bounds.Height / 2;
            if (Math.Abs(offset) < distance)
            {
                distance = Math.Abs(offset);
                var insertion = IndexFromContainer(item) + (offset >= 0 ? 1 : 0);
                to = insertion > from ? insertion - 1 : insertion;
                HideMarker();
                if (to != from && item.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "PART_Insert") is { } line)
                {
                    marker = line;
                    line.VerticalAlignment = offset < 0 ? VerticalAlignment.Top : VerticalAlignment.Bottom;
                    line.IsVisible = true;
                }
            }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (drag == e.Pointer)
        {
            position = e.GetPosition(this);
            UpdateDrop();
            Finish(new Rect(Bounds.Size).Contains(position));
            e.Handled = true;
            return;
        }
        base.OnPointerReleased(e);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        Finish(false);
        base.OnPointerCaptureLost(e);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Finish(false);
        base.OnDetachedFromVisualTree(e);
    }

    private void HideMarker()
    {
        if (marker is not null)
        {
            marker.IsVisible = false;
            marker = null;
        }
    }

    private void Finish(bool commit)
    {
        if (drag is not { } active)
        {
            return;
        }
        drag = null;
        scroll.Stop();
        HideMarker();
        if (active.Captured == this)
        {
            active.Capture(null);
        }
        if (commit && from != to && (uint)from < ItemCount && (uint)to < ItemCount && Equals(source, Items[from]))
        {
            Reordered?.Invoke(from, to);
        }
        source = null;
    }
}
