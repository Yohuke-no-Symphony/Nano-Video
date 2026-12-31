using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

internal sealed partial record ScriptBuild
{
    // Prefer the precise type, then the document / resource views accepted by AssetReader.
    private static readonly Type[] previewTypes =
    [
        typeof(EventScoreAsset), typeof(RigAnimation), typeof(RigAnimator), typeof(RigMask),
        typeof(MaterialAsset), typeof(TextStyleAsset), typeof(TextAsset), typeof(TimelineDocument),
        typeof(GraphAsset), typeof(ScriptAsset), typeof(ProjectAsset), typeof(AssetMediaInfo),
        typeof(AssetFolder), typeof(DataAssetDocument), typeof(ProjectResource), typeof(AssetInfo)
    ];

    internal InspectorRegistration? PreviewFor(AssetInfo asset)
    {
        if (asset.Missing || !Inspectors.Any(item => item.Preview))
        {
            return null;
        }
        if (asset.Type == AssetType.DataAsset &&
            DataAssets.FirstOrDefault(item => item.Id == asset.DataType) is { } schema &&
            new InspectorCatalog(Inspectors).Editor(schema.TypeName, schema.BaseTypes) is { Preview: true } editor)
        {
            return editor;
        }
        foreach (var type in previewTypes)
        {
            if (AssetReader.Supports(asset, type) &&
                Inspectors.FirstOrDefault(item => item.Preview && item.Target == type.FullName) is { } preview)
            {
                return preview;
            }
        }
        return null;
    }
}
