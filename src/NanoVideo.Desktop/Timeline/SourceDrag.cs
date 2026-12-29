using Avalonia.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Timeline;

internal static class SourceDrag
{
    internal static DataFormat<SourceSelection> Format { get; } =
        DataFormat.CreateInProcessFormat<SourceSelection>("NanoVideo.SourceSelection");
    private static readonly DataFormat<string> label =
        DataFormat.CreateStringApplicationFormat("NanoVideo.SourceSelection.Label");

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
