using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Playable duration and rotated display dimensions of local media.</summary>
public sealed record MediaInfo(VideoTime DurationSeconds, int Width, int Height, bool HasAudio, int VideoStreamIndex)
{
    internal int Rotation { get; init; }
    public bool HasVideo => VideoStreamIndex >= 0;
    public double FrameRate { get; init; }
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public VideoTime VideoStartSeconds { get; init; }
    public VideoTime AudioOffsetSeconds { get; init; }
}
