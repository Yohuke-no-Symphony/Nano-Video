namespace NanoVideo.Media;

/// <summary>候选速度范围。相同音源在不同范围下独立缓存，允许收窄到一个已知速度。</summary>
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
