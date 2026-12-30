using System.Text.Json.Serialization;
using NanoVideo.Core.Graph;

namespace NanoVideo.Core.Assets;

/// <summary>工程内的资源描述。外链和内嵌资源没有可寻址的工程文件路径，按 Id 访问。</summary>
public sealed record AssetInfo(Guid Id, string Name, AssetType Type, string? Path, Guid FolderId, string Folder,
    bool Linked = false, bool Missing = false, GraphKind? GraphKind = null)
{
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
