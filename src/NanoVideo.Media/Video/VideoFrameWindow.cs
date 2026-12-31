using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Half-open source presentation interval. The last frame ends at the end of the asset.</summary>
public readonly record struct VideoFrameWindow(VideoFrame Frame, VideoTime EndSeconds)
{
    public bool Contains(VideoTime seconds)
    {
        var upper = seconds + VideoSource.PTS_ROUNDING_SECONDS;
        return seconds >= 0 && upper >= Frame.Seconds && upper < EndSeconds;
    }
}
