namespace VisualMusic.Media;

/// <summary>本地媒体的可播放时长与旋转后的显示尺寸。</summary>
public sealed record MediaInfo(double DurationSeconds, int Width, int Height, bool HasAudio, int VideoStreamIndex)
{
    public bool HasVideo => VideoStreamIndex >= 0;
}
