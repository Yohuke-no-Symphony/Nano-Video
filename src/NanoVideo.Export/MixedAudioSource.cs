namespace NanoVideo.Export;

/// <summary>Supplies stereo floating-point PCM trimmed to the export range with interleaved left and right channels.</summary>
public sealed record MixedAudioSource(int SampleRate, Func<Stream, CancellationToken, Task> WriteAsync);
