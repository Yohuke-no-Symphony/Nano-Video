using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record ProjectResource(Guid Id, string Path, string Source = "")
{
    [JsonIgnore]
    public string? FrozenPath { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AssetOrigin? Origin { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImportProfile? ImportProfile { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AssetMember? SubAsset { get; init; }

    [JsonIgnore]
    public string PhysicalPath => SubAsset is null ? Path : Path[..Path.LastIndexOf('/')];

    public bool Missing { get; init; }
    public string? Revision { get; init; }

    [JsonIgnore]
    public string Name => SubAsset?.Name ?? Origin?.Name ?? System.IO.Path.GetFileName(Path);

    [JsonIgnore]
    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();

    [JsonIgnore]
    public bool IsText => IsTextExtension(Extension);

    [JsonIgnore]
    public bool IsFont => IsFontExtension(Extension);

    [JsonIgnore]
    public bool IsTextAsset => Extension is ".json" or ".csv" or ".txt" or ".tsv" or ".xml" or ".yaml" or ".yml" or ".md";

    public static bool IsTextExtension(string extension) => extension.ToLowerInvariant() is
        ".nvasset" or ".asmdef" or ".asmref" or ".axaml" or ".hlsli" or ".nvmat" or ".nvstyle" or ".nvrig" or ".nvpose" or ".nvanim" or ".nvcontroller";

    public static bool IsDataExtension(string extension) => extension.ToLowerInvariant() is ".json" or ".csv" or ".txt" or ".bin" or ".tsv" or ".xml" or ".dat";

    public static bool IsFontExtension(string extension) => extension.ToLowerInvariant() is ".ttf" or ".otf" or ".ttc" or ".otc";
}
