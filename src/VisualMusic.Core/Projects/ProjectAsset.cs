using System.Text.Json.Serialization;

namespace VisualMusic.Core.Projects;

public sealed record ProjectAsset(Guid Id, AssetKind Kind, string Path, bool Linked, double OffsetSeconds = 0)
{
    public int[] MarchGroups { get; init; } = [];
    public int[] SuiteGroups { get; init; } = [];
    public string? Fingerprint { get; init; }
    public string? Alias { get; init; }
    [JsonIgnore]
    public string Name => Alias ?? System.IO.Path.GetFileName(Path);
}
