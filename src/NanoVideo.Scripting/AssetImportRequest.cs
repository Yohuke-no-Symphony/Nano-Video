using System.Text.Json;
using NanoVideo.Core.Assets;

namespace NanoVideo.Scripting;

public sealed record AssetImportRequest(string Id, Guid SourceId, string Path, byte[] Bytes, JsonElement? Settings = null)
{
    public EventScoreAsset? BuiltInScore { get; init; }
}
