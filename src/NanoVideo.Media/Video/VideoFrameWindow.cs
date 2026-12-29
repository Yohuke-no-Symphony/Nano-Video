namespace NanoVideo.Media;

/// <summary>按源显示时间戳定义的左闭右开区间，末帧截止于素材结束。</summary>
public readonly record struct VideoFrameWindow(VideoFrame Frame, double EndSeconds)
{
    public bool Contains(double seconds)
    {
        var upper = seconds + VideoSource.PTS_ROUNDING_SECONDS;
        return seconds >= 0 && upper >= Frame.Seconds && upper < EndSeconds;
    }
}
