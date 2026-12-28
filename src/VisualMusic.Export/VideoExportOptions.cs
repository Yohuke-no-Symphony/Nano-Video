namespace VisualMusic.Export;

public sealed record VideoExportOptions(
    string? FfprobePath = null,
    VideoCodec Codec = VideoCodec.H264,
    bool PreferHardware = false,
    IReadOnlyList<VideoChapter>? Chapters = null,
    bool CopyCompatibleAudio = true,
    bool Overwrite = false,
    MixedAudioSource? Mix = null);
