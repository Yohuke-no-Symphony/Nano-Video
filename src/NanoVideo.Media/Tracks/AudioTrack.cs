using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Track offset in project seconds. Positive values delay playback and negative values advance it. The caller owns Source.</summary>
public sealed record AudioTrack(Guid Id, AudioSource Source, VideoTime OffsetSeconds = default)
{
    public VideoTime ToSourceTime(VideoTime seconds) => seconds - OffsetSeconds;

    public AudioAnalysis Analyze(VideoTime seconds, int bands = 64) => Source.Analyze(ToSourceTime(seconds), bands);
}
