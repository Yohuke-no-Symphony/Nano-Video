using NanoVideo.Core.Projects;

namespace NanoVideo.Export;

/// <summary>Policies for video encoding, audio tracks, chapters and export destinations.</summary>
public sealed record VideoExportOptions(
    string? FfprobePath = null,
    VideoCodec Codec = VideoCodec.H264,
    HardwareMode EncodeMode = HardwareMode.Auto,
    IReadOnlyList<VideoChapter>? Chapters = null,
    bool CopyCompatibleAudio = true,
    bool Overwrite = false,
    MixedAudioSource? Mix = null,
    Action<string, string?>? EncoderSelected = null,
    VideoExportSettings? Settings = null);
