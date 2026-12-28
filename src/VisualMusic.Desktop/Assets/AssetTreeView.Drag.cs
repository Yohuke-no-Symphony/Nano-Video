using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace VisualMusic.Desktop.Assets;

public sealed partial class AssetTreeView
{
    internal static DataFormat<AssetTreeRow> RowFormat { get; } =
        DataFormat.CreateInProcessFormat<AssetTreeRow>("VisualMusic.AssetRow");
    private static readonly DataFormat<string> nativeFormat =
        DataFormat.CreateStringApplicationFormat("VisualMusic.AssetRow.Label");
    private PointerPressedEventArgs? pointer;
    private Point start;
    private AssetTreeRow? dragging;
    private ListBoxItem? highlighted;

    private void InitializeDrag()
    {
        Tree.AddHandler(PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, true);
        Tree.AddHandler(PointerMovedEvent, OnDrag, RoutingStrategies.Tunnel, true);
        Tree.AddHandler(PointerReleasedEvent, (_, _) => pointer = null, RoutingStrategies.Tunnel, true);
        DragDrop.SetAllowDrop(Tree, true);
        Tree.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        Tree.AddHandler(DragDrop.DragLeaveEvent, (_, _) => Highlight(null));
        Tree.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        pointer = null;
        var row = RowAt(e.Source);
        var properties = e.GetCurrentPoint(this).Properties;
        if (properties.IsRightButtonPressed)
        {
            Model.Selected = row;
        }
        else if (properties.IsLeftButtonPressed && row is { Editable: true } or { PresetId: not null } &&
                 (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is null)
        {
            pointer = e;
            start = e.GetPosition(this);
            dragging = row;
        }
    }

    private async void OnDrag(object? sender, PointerEventArgs e)
    {
        if (pointer is not { } pressed || dragging is not { } row || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || ((Vector)(e.GetPosition(this) - start)).Length < 5)
        {
            return;
        }
        pointer = null;
        dragging = null;
        using DataTransfer data = new();
        var item = DataTransferItem.Create(RowFormat, row);
        item.Set(nativeFormat, row.Name);
        data.Add(item);
        try
        {
            await DragDrop.DoDragDropAsync(pressed, data, row.ReadOnly ? DragDropEffects.Copy :
                DragDropEffects.Move | DragDropEffects.Copy);
        }
        finally
        {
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

    private AssetTreeRow? Destination(DragEventArgs e, AssetTreeRow row)
    {
        var hit = Tree.InputHitTest(e.GetPosition(Tree)) as Visual;
        var folder = RowAt(hit);
        return folder is { IsFolder: true } && Model.Visible.Contains(row) && Model.CanMove(row, folder.Id)
            ? folder : null;
    }

    internal static string[] DroppedPaths(DragEventArgs e) =>
        e.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().Select(file => file.TryGetLocalPath())
            .OfType<string>().Distinct(StringComparer.Ordinal).ToArray() ?? [];

    private AssetTreeRow? DropFolder(DragEventArgs e)
    {
        var hit = Tree.InputHitTest(e.GetPosition(Tree)) as Visual;
        return RowAt(hit) is { IsFolder: true, ReadOnly: false } folder ? folder : null;
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (e.DataTransfer.TryGetValue(RowFormat) is not { } row)
        {
            if (e.DataTransfer.Contains(DataFormat.File))
            {
                Highlight(DropFolder(e) is { } target ? Tree.ContainerFromItem(target) as ListBoxItem : null);
                e.DragEffects = DragDropEffects.Copy;
                e.Handled = true;
            }
            return;
        }
        var folder = Destination(e, row);
        Highlight(folder is null ? null : Tree.ContainerFromItem(folder) as ListBoxItem);
        e.DragEffects = folder is null ? DragDropEffects.None : DragDropEffects.Move;
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        Highlight(null);
        if (e.DataTransfer.TryGetValue(RowFormat) is { } row && Destination(e, row) is { } target)
        {
            e.DragEffects = DragDropEffects.Move;
            e.Handled = true;
            _ = ApplyAsync(() => Model.Move(row, target.Id));
        }
        else if (DroppedPaths(e) is { Length: > 0 } files)
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
            FilesDropped?.Invoke(files, DropFolder(e)?.Id);
        }
    }
}
