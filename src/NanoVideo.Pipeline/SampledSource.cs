using NanoVideo.Media;

namespace NanoVideo.Pipeline;

internal readonly record struct SampledSource(double Seconds, AudioSource? Audio = null, ScorePerformance? Notes = null,
    AudioMix? Mix = null, DualWindowSpectrum? Spectrum = null, double SpectrumStart = 0)
{
    internal AudioAnalysis Analyze() => Mix?.Analyze(Seconds, DualWindowSpectrum.BANDS)
        ?? Audio?.Analyze(Seconds, DualWindowSpectrum.BANDS) ?? AudioAnalysis.Silence(DualWindowSpectrum.BANDS);

    internal float[] Bands() => Spectrum?.SpectrumAt(Seconds - SpectrumStart) ?? new float[DualWindowSpectrum.BANDS];
}
