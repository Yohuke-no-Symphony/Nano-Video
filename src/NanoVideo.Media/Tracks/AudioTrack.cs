namespace NanoVideo.Media;

/// <summary>Track offset in project seconds. Positive values delay playback and negative values advance it. The caller owns Source.</summary>
public sealed record AudioTrack(Guid Id, AudioSource Source, double OffsetSeconds = 0)
{
    public double ToSourceTime(double seconds) => seconds - OffsetSeconds;

    public AudioAnalysis Analyze(double seconds, int bands = 64) => Source.Analyze(ToSourceTime(seconds), bands);
}
