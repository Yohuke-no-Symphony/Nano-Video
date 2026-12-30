namespace NanoVideo.Core.Assets;

/// <summary>项目目录中的对象类型。媒体仍使用 ProjectAsset.Kind 表达具体播放类别。</summary>
public enum AssetType
{
    Folder,
    Audio,
    Midi,
    Image,
    Video,
    Timeline,
    Graph,
    Script,
    Shader,
    Material,
    TextStyle,
    ShaderInclude,
    Font,
    Resource
}
