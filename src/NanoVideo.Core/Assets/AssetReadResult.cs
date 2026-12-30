namespace NanoVideo.Core.Assets;

public sealed record AssetReadResult(byte[]? Data = null, long Length = 0, string? Hash = null,
    AssetMediaInfo? MediaInfo = null);
