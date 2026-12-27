namespace VisualMusic.Media;

/// <summary>轨道偏移使用工程秒数。正值延后，负值提前。调用方管理 Source 的生命周期。</summary>
public sealed record AudioTrack(Guid Id, AudioSource Source, double OffsetSeconds = 0)
{
    public double ToSourceTime(double seconds) => seconds - OffsetSeconds;

    public AudioAnalysis Analyze(double seconds, int bands = 64) => Source.Analyze(ToSourceTime(seconds), bands);
}
