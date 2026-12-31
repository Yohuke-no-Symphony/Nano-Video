using System.Collections.Immutable;

namespace NanoVideo.Core.Frames;

/// <summary>Analysis of the selected audio at the current sample time, including overlapping clips.</summary>
public sealed record AudioAnalysisSnapshot(float Energy, ImmutableArray<float> Spectrum, ImmutableArray<float> Waveform);
