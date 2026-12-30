using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;

namespace NanoVideo.Desktop.Automation;

internal sealed record McpAssetSummary(Guid AssetId, string Kind, string Name, string? Path,
    Guid FolderId, string Folder, string ReferenceType, bool Missing, bool MissingReference, GraphKind? GraphKind)
{
    internal static McpAssetSummary From(AssetInfo item) => new(item.Id,
        JsonNamingPolicy.CamelCase.ConvertName(item.Type.ToString()), item.Name, item.Path, item.FolderId, item.Folder,
        item.Linked ? "linked" : string.IsNullOrEmpty(item.Path) ? "embedded" : "project",
        item.Missing, item.MissingReference, item.GraphKind);
}
