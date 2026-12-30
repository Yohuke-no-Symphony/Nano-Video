using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record ProjectResource(Guid Id, string Path, string Source = "")
{
    [JsonIgnore]
    public string? FrozenPath { get; init; }

    public bool Missing { get; init; }
    public string? Revision { get; init; }

    [JsonIgnore]
    public string Name => System.IO.Path.GetFileName(Path);

    [JsonIgnore]
    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();

    [JsonIgnore]
    public bool IsText => Extension is ".hlsli" or ".nvmat" or ".nvstyle";

    [JsonIgnore]
    public bool IsFont => IsFontExtension(Extension);

    public static bool IsDataExtension(string extension) => extension.ToLowerInvariant() is ".json" or ".csv" or ".txt" or ".bin" or ".tsv" or ".xml" or ".dat";

    public static bool IsFontExtension(string extension) => extension.ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc";
}
