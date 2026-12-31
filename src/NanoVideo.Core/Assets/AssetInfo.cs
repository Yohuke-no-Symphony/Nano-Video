using System.Text.Json.Serialization;
using NanoVideo.Core.Graph;

namespace NanoVideo.Core.Assets;

/// <summary>Describes an asset by project path or, for embedded data, by ID.</summary>
public sealed record AssetInfo(Guid Id, string Name, AssetType Type, string? Path, Guid FolderId, string Folder,
    bool Missing = false, GraphKind? GraphKind = null)
{
    public Guid? ParentAssetId { get; init; }
    public string? LocalKey { get; init; }
    public string? DataType { get; init; }
    public bool IsMainOutput { get; init; }

    public bool MissingReference { get; init; }

    [JsonIgnore]
    public string Extension => Type switch
    {
        AssetType.Folder => "",
        AssetType.Timeline => ".nvtimeline",
        AssetType.Graph => ".nvgraph",
        AssetType.Shader => ".hlsl",
        AssetType.Script => ".cs",
        _ => System.IO.Path.GetExtension(Path ?? Name).ToLowerInvariant()
    };
}
