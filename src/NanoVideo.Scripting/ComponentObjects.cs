using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>在检查器和离线求值前按组件声明核对对象类型，不加载用户程序集。</summary>
public static class ComponentObjects
{
    public static bool Accepts(ComponentObjectKind kind, ProjectAsset asset) => kind switch
    {
        ComponentObjectKind.Any => true,
        ComponentObjectKind.Image => asset.Kind == AssetKind.Image,
        ComponentObjectKind.Video => asset.Kind == AssetKind.Video,
        ComponentObjectKind.Texture => SourceCompatibility.Accepts(AssetKind.Image, asset.Kind),
        ComponentObjectKind.Audio => SourceCompatibility.Accepts(AssetKind.Audio, asset.Kind),
        ComponentObjectKind.Midi => asset.Kind == AssetKind.Midi,
        _ => false
    };

    public static bool Accepts(ComponentObjectKind kind, ProjectResource resource) => !resource.Missing && kind switch
    {
        ComponentObjectKind.Any => true,
        ComponentObjectKind.Material => resource.Extension == ".nvmat",
        ComponentObjectKind.TextStyle => resource.Extension == ".nvstyle",
        ComponentObjectKind.Font => resource.IsFont,
        _ => false
    };

    public static bool Accepts(ComponentObjectKind kind, ProjectDocument document, Guid id) =>
        kind is ComponentObjectKind.Any or ComponentObjectKind.Track && document.Sequence.Tracks.Any(track => track.Id == id) ||
        kind is ComponentObjectKind.Any or ComponentObjectKind.Clip &&
            document.Sequence.Tracks.Any(track => track.Clips.Any(clip => clip.Id == id)) ||
        document.Assets.Any(asset => asset.Id == id && Accepts(kind, asset)) ||
        document.Resources.Any(resource => resource.Id == id && Accepts(kind, resource));
}
