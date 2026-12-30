namespace NanoVideo.Media;

/// <summary>Half-open source presentation interval. The last frame ends at the end of the asset.</summary>
public readonly record struct VideoFrameWindow(VideoFrame Frame, double EndSeconds)
{
    public bool Contains(double seconds)
    {
        var upper = seconds + VideoSource.PTS_ROUNDING_SECONDS;
        return seconds >= 0 && upper >= Frame.Seconds && upper < EndSeconds;
    }
}
