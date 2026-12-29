using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Assets;

public sealed partial class AssetTreeView
{
    internal static DataFormat<AssetTreeRow> RowFormat { get; } =
        DataFormat.CreateInProcessFormat<AssetTreeRow>("NanoVideo.AssetRow");
    private static readonly DataFormat<AssetTreeRow[]> selectionFormat =
        DataFormat.CreateInProcessFormat<AssetTreeRow[]>("NanoVideo.AssetRows");
    private static readonly DataFormat<string> nativeFormat =
        DataFormat.CreateStringApplicationFormat("NanoVideo.AssetRow.Label");
    private PointerPressedEventArgs? pointer;
    private IPointer? inspectionPointer;
    private AssetTreeRow? inspectionRow;
    private Point start;
    private AssetTreeRow[] dragging = [];
    private bool marquee;
    private ListBoxItem? highlighted;

    private void InitializeDrag()
    {
        foreach (var list in new[] { Tree, Folders })
        {
            list.AddHandler(PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, true);
            list.AddHandler(PointerMovedEvent, OnDrag, RoutingStrategies.Tunnel, true);
            list.AddHandler(PointerReleasedEvent, OnRelease, RoutingStrategies.Tunnel, true);
            list.AddHandler(KeyDownEvent, (_, e) =>
            {
                if (e.Key is Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or
                    Key.Space or Key.Left or Key.Right || e.Key == Key.A && (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
                {
                    InspectRows(list);
                }
            }, RoutingStrategies.Bubble, true);
            list.PointerCaptureLost += (_, _) => EndMarquee();
            DragDrop.SetAllowDrop(list, true);
            list.AddHandler(DragDrop.DragOverEvent, OnDragOver);
            list.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Highlight(null));
            list.AddHandler(DragDrop.DropEvent, OnDrop);
        }
    }

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        pointer = null;
        inspectionPointer = null;
        inspectionRow = null;
        var row = RowAt(e.Source);
        var properties = e.GetCurrentPoint(this).Properties;
        if (properties.IsRightButtonPressed)
        {
            if (row is null || !Tree.SelectedItems!.Contains(row))
            {
                Tree.SelectedItems!.Clear();
                Model.Selected = row;
            }
            e.Handled = true;
            return;
        }
        if (!properties.IsLeftButtonPressed ||
            (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is not null ||
            (e.Source as Visual)?.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>(includeSelf: true) is not null)
        {
            return;
        }
        start = e.GetPosition(Tree);
        if (e.ClickCount == 1)
        {
            inspectionPointer = e.Pointer;
            inspectionRow = row;
        }
        if (row is null && sender == Tree)
        {
            Tree.SelectedItems!.Clear();
            Model.Selected = null;
            marquee = true;
            e.Pointer.Capture(Tree);
            e.Handled = true;
            return;
        }
        if (row is not ({ Editable: true } or { PresetId: not null }) || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }
        pointer = e;
        if (sender == Tree && Tree.SelectedItems!.Contains(row) && Tree.SelectedItems.Count > 1)
        {
            dragging = Rows();
            e.Handled = true;
        }
        else
        {
            dragging = [row];
        }
    }

    private void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        var inspect = inspectionPointer == e.Pointer && (marquee ||
            inspectionRow is { } rowAtPress && Model.Find(rowAtPress.Id) == rowAtPress &&
            ((Vector)(e.GetPosition(Tree) - start)).Length < 5);
        inspectionPointer = null;
        inspectionRow = null;
        if (marquee)
        {
            EndMarquee();
            e.Pointer.Capture(null);
            e.Handled = true;
        }
        else if (pointer is not null && dragging.Length > 1 && RowAt(e.Source) is { } row)
        {
            Tree.SelectedItem = row;
        }
        pointer = null;
        if (inspect)
        {
            InspectRows(sender);
        }
    }

    private void EndMarquee()
    {
        marquee = false;
        SelectionBox.IsVisible = false;
    }

    private async void OnDrag(object? sender, PointerEventArgs e)
    {
        var point = e.GetPosition(Tree);
        if (marquee)
        {
            var rect = new Rect(start, point).Normalize();
            Canvas.SetLeft(SelectionBox, rect.X);
            Canvas.SetTop(SelectionBox, rect.Y);
            SelectionBox.Width = rect.Width;
            SelectionBox.Height = rect.Height;
            SelectionBox.IsVisible = true;
            foreach (var container in Tree.GetRealizedContainers().OfType<ListBoxItem>())
            {
                if (container.TranslatePoint(default, Tree) is { } origin && container.DataContext is AssetTreeRow entry)
                {
                    var hit = rect.Intersects(new Rect(origin, container.Bounds.Size));
                    if (hit && !Tree.SelectedItems!.Contains(entry))
                    {
                        Tree.SelectedItems.Add(entry);
                    }
                    else if (!hit)
                    {
                        Tree.SelectedItems!.Remove(entry);
                    }
                }
            }
            e.Handled = true;
            return;
        }
        if (pointer is not { } pressed || dragging.Length == 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || ((Vector)(point - start)).Length < 5)
        {
            return;
        }
        pointer = null;
        // A drag must leave the previous inspector in place, including when the drop is cancelled.
        inspectionPointer = null;
        inspectionRow = null;
        var row = dragging[0];
        using DataTransfer data = new();
        var item = DataTransferItem.Create(RowFormat, row);
        item.Set(selectionFormat, dragging);
        item.Set(nativeFormat, row.Name);
        data.Add(item);
        try
        {
            await DragDrop.DoDragDropAsync(pressed, data, row.ReadOnly ? DragDropEffects.Copy :
                DragDropEffects.Move | DragDropEffects.Copy);
        }
        finally
        {
            dragging = [];
            Highlight(null);
        }
    }

    private void Highlight(ListBoxItem? target)
    {
        if (highlighted == target)
        {
            return;
        }
        highlighted?.Classes.Remove("drop");
        target?.Classes.Add("drop");
        highlighted = target;
    }

    internal static string[] DroppedPaths(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.Select(file => file.TryGetLocalPath())
            .OfType<string>().Distinct(StringComparer.Ordinal).ToArray() ?? [];

    internal static AssetTreeRow[] DraggedRows(DragEventArgs e) =>
        e.DataTransfer.TryGetValue(selectionFormat) ?? (e.DataTransfer.TryGetValue(RowFormat) is { } row ? [row] : []);

    private AssetTreeRow? Destination(ListBox list, DragEventArgs e)
    {
        var hit = list.InputHitTest(e.GetPosition(list)) as Visual;
        var row = RowAt(hit);
        var target = row is { IsFolder: true } ? row : row?.ParentId is { } parent ? Model.Find(parent) : Model.CurrentDirectory;
        return target is { ReadOnly: false } && DraggedRows(e).All(item => Model.Find(item.Id) == item && Model.CanMove(item, target.Id))
            ? target : null;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var list = (ListBox)sender!;
        var folder = Destination(list, e);
        Highlight(folder is null ? null : list.ContainerFromItem(folder) as ListBoxItem);
        e.DragEffects = folder is null ? DragDropEffects.None : DraggedRows(e).Length > 0 ? DragDropEffects.Move :
            e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        Highlight(null);
        if (Destination((ListBox)sender!, e) is not { } target)
        {
            e.DragEffects = DragDropEffects.None;
            return;
        }
        if (DraggedRows(e) is { Length: > 0 } rows)
        {
            e.DragEffects = DragDropEffects.Move;
            e.Handled = true;
            _ = ApplyAsync(() => Model.Move(rows, target.Id));
        }
        else if (DroppedPaths(e) is { Length: > 0 } files)
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
            FilesDropped?.Invoke(files, target.Id);
        }
    }
}
