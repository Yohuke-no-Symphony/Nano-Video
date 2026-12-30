using NanoVideo.Core.Assets;

namespace NanoVideo.Core.Scripting;

public sealed record EditorAction(EditorActionKind Kind, Guid AssetId, int? Line = null, Guid[]? AssetIds = null)
{
    internal bool ValidFor(AssetReader assets, EditorChangeSet? changes = null)
    {
        bool Available(Guid id) => id != Guid.Empty &&
            (assets.GetAssetInfo(id) is not null || changes?.AssetEdits?.Any(edit => edit is not null && edit.Id == id &&
                edit.Operation is EditorAssetOperation.CreateFolder or EditorAssetOperation.CreateText) == true) &&
            changes?.AssetEdits?.Any(edit => edit is not null && edit.Id == id && edit.Operation == EditorAssetOperation.Delete) != true;

        if (!Enum.IsDefined(Kind) || !Available(AssetId) ||
            Line.HasValue && (Kind != EditorActionKind.Open || Line <= 0))
        {
            return false;
        }
        return AssetIds is null || Kind == EditorActionKind.Select && AssetIds.Length != 0 && AssetIds[0] == AssetId &&
            AssetIds.Distinct().Count() == AssetIds.Length && AssetIds.All(Available);
    }
}
