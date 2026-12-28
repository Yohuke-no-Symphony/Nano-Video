using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record ProjectAsset(Guid Id, AssetKind Kind, string Path, bool Linked, double OffsetSeconds = 0)
{
    public string? Fingerprint { get; init; }
    public string? Alias { get; init; }
    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    [JsonIgnore]
    public string Name => Alias ?? System.IO.Path.GetFileName(Path);
}
