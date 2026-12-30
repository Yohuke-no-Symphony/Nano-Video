using NanoVideo.Localization;

namespace NanoVideo.Export;

public sealed record VideoExportCapabilities(VideoCodec Codec, string Title, string Name, string Tag, int Minimum,
    int Maximum, bool Hardware, IReadOnlyList<VideoContainer> Containers)
{
    public bool ProRes => Codec is VideoCodec.ProRes4444 or VideoCodec.ProRes4444Xq;

    public static IReadOnlyList<VideoExportCapabilities> All { get; } =
    [
        new(VideoCodec.H264, "H.264", "h264", "avc1", 0, 51, true, [VideoContainer.Mp4, VideoContainer.Mkv]),
        new(VideoCodec.Hevc, "HEVC / H.265", "hevc", "hvc1", 0, 51, true, [VideoContainer.Mp4, VideoContainer.Mkv]),
        new(VideoCodec.Vp8, "VP8", "vp8", "", 0, 63, false, [VideoContainer.Mkv, VideoContainer.WebM]),
        new(VideoCodec.Vp9, "VP9", "vp9", "vp09", 0, 63, OperatingSystem.IsWindows(),
            [VideoContainer.Mkv, VideoContainer.WebM, VideoContainer.Mp4]),
        new(VideoCodec.Av1, "AV1", "av1", "av01", 1, 63, OperatingSystem.IsWindows(),
            [VideoContainer.Mkv, VideoContainer.WebM, VideoContainer.Mp4]),
        new(VideoCodec.ProRes4444, "ProRes 4444", "prores", "ap4h", 0, 0, false, [VideoContainer.Mov]),
        new(VideoCodec.ProRes4444Xq, "ProRes 4444 XQ", "prores", "ap4x", 0, 0, false, [VideoContainer.Mov])
    ];

    public static VideoExportCapabilities Get(VideoCodec codec) =>
        All.FirstOrDefault(item => item.Codec == codec) ?? throw new InvalidDataException(LanguageCatalog.Get("Output.Incompatible"));

    public static IReadOnlyList<AudioExportMode> AudioModes(VideoContainer container) => container switch
    {
        VideoContainer.Mov => [AudioExportMode.Pcm, AudioExportMode.Aac, AudioExportMode.CopyCompatible, AudioExportMode.None],
        VideoContainer.WebM => [AudioExportMode.Opus, AudioExportMode.CopyCompatible, AudioExportMode.None],
        _ => [AudioExportMode.CopyCompatible, AudioExportMode.Aac, AudioExportMode.Opus, AudioExportMode.None]
    };
}
