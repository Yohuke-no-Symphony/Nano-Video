namespace NanoVideo.Desktop.Assets;

internal sealed record AssetDependencyItem(AssetTreeRow Asset, string Folder)
{
    public string Tooltip => $"{Folder} / {Asset.Name}\n{Asset.Summary}";
}
