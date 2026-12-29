namespace NanoVideo.Media;

/// <summary>按 48 kHz 绝对帧位置填满本次试听的交错立体声缓冲。</summary>
public delegate void AudioSampleReader(long firstSample, Span<float> stereo);
