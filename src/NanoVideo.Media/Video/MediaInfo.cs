namespace NanoVideo.Media;

/// <summary>本地媒体的可播放时长与旋转后的显示尺寸。</summary>
public sealed record MediaInfo(double DurationSeconds, int Width, int Height, bool HasAudio, int VideoStreamIndex)
{
    internal int Rotation { get; init; }
    public bool HasVideo => VideoStreamIndex >= 0;
    public double FrameRate { get; init; }
    public int SampleRate { get; init; }
    public int Channels { get; init; }
    public double VideoStartSeconds { get; init; }
    public double AudioOffsetSeconds { get; init; }
}
