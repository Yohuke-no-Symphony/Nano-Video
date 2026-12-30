namespace NanoVideo.Media;

/// <summary>Fill the audition buffer with interleaved stereo at an absolute 48 kHz frame position.</summary>
public delegate void AudioSampleReader(long firstSample, Span<float> stereo);
