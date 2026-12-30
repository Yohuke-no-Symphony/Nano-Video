namespace NanoVideo.Core.Assets;

/// <summary>Requests content by ID from the current catalog only. Count limits the bytes returned in this block.</summary>
public sealed record AssetReadRequest(Guid Id, AssetReadKind Kind = AssetReadKind.Bytes, long Offset = 0, int Count = 0);
