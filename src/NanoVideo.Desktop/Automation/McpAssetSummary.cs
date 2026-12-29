namespace NanoVideo.Desktop.Automation;

internal sealed record McpAssetSummary(Guid AssetId, string Kind, string Name, string? Path,
    Guid FolderId, string Folder, string ReferenceType, bool Missing);
