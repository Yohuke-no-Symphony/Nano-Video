using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Timeline;

internal static class SourceDrag
{
    internal static DataFormat<SourceSelection> Format { get; } =
        DataFormat.CreateInProcessFormat<SourceSelection>("NanoVideo.SourceSelection");
    private static readonly DataFormat<string> label =
        DataFormat.CreateStringApplicationFormat("NanoVideo.SourceSelection.Label");

    internal static MenuItem Menu(ProjectAsset asset, NamedSubclip range, Action select, bool active = false)
    {
        var item = WorkbenchMenu.Item(active ? "Check" : "Cut",
            $"{range.Name}   {TimelineRange.Format(range.Selection.Duration)}", select);
        ToolTip.SetTip(item, UiLanguage.Get("SourceUse"));
        PointerPressedEventArgs? press = null;
        var origin = default(Point);
        item.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(item).Properties.IsLeftButtonPressed)
            {
                press = e;
                origin = e.GetPosition(item);
            }
        }, RoutingStrategies.Tunnel, true);
        item.AddHandler(InputElement.PointerReleasedEvent, (_, _) => press = null, RoutingStrategies.Tunnel, true);
        item.AddHandler(InputElement.PointerMovedEvent, async (_, e) =>
        {
            if (press is not { } start || !e.GetCurrentPoint(item).Properties.IsLeftButtonPressed ||
                ((Vector)(e.GetPosition(item) - origin)).Length < 5)
            {
                return;
            }
            press = null;
            e.Handled = true;
            await StartAsync(start, asset, range.Selection);
        }, RoutingStrategies.Tunnel, true);
        return item;
    }

    internal static DataTransfer CreateData(ProjectAsset asset, SourceSelection selection)
    {
        var row = new AssetTreeRow(asset.Id, asset.Name, null) { Asset = asset, ReadOnly = true };
        var item = DataTransferItem.Create(AssetTreeView.RowFormat, row);
        item.Set(Format, selection);
        item.Set(label, asset.Name);
        var data = new DataTransfer();
        data.Add(item);
        return data;
    }

    public static async Task<DragDropEffects> StartAsync(PointerPressedEventArgs pressed, ProjectAsset asset,
        SourceSelection selection)
    {
        using var data = CreateData(asset, selection);
        return await DragDrop.DoDragDropAsync(pressed, data, DragDropEffects.Copy);
    }
}
