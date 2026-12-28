namespace NanoVideo.Core.Projects;

/// <summary>判断媒体或剪辑可以向节点提供的数据类型。</summary>
public static class SourceCompatibility
{
    /// <summary>视频可提供画面和内嵌音频，实际音频流由媒体探测判定。</summary>
    public static bool Accepts(AssetKind input, AssetKind asset) =>
        asset == input || asset == AssetKind.Video && input is AssetKind.Image or AssetKind.Audio;

    /// <summary>按剪辑当前拥有的内容筛选绑定候选项。</summary>
    public static bool Accepts(AssetKind input, Clip clip) => input switch
    {
        AssetKind.Audio => clip.HasSound,
        AssetKind.Midi => clip.Kind == ClipKind.Midi,
        AssetKind.Image => clip.HasPicture,
        _ => false
    };
}
