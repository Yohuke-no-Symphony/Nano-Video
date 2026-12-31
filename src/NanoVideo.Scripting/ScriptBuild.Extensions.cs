using NanoVideo.Core.Assets;

namespace NanoVideo.Scripting;

internal sealed partial record ScriptBuild
{
    public DataAssetSchema[] DataAssets { get; init; } = [];
    public ImporterSchema[] Importers { get; init; } = [];
    public MenuItemSchema[] MenuItems { get; init; } = [];

    internal DataAssetDocument Document(DataAsset asset, string? icon)
    {
        if (asset is EventScoreAsset score)
        {
            score.Validate();
            return DataAssetDocument.From(score, EventScoreAsset.TYPE_ID, icon);
        }
        var id = DataAssets.Single(item => item.TypeName == asset.GetType().FullName).Id;
        return DataAssetDocument.From(asset, id, icon);
    }
}
