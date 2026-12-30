namespace NanoVideo.Media;

/// <summary>Candidate tempo range. Each range has its own cache and may specify a single known tempo.</summary>
public sealed record BeatAnalysisOptions(double MinimumBpm = 55, double MaximumBpm = 210)
{
    internal void Validate()
    {
        if (!double.IsFinite(MinimumBpm) || MinimumBpm <= 0 || !double.IsFinite(60d * AudioMix.SAMPLE_RATE / MinimumBpm))
        {
            throw new ArgumentOutOfRangeException(nameof(MinimumBpm));
        }
        if (!double.IsFinite(MaximumBpm) || MaximumBpm < MinimumBpm || MaximumBpm > 60d * AudioMix.SAMPLE_RATE)
        {
            throw new ArgumentOutOfRangeException(nameof(MaximumBpm));
        }
    }
}
