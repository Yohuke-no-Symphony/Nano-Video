namespace VisualMusic.Export;

/// <summary>为导出范围提供已经裁切过的双声道浮点 PCM，左右声道交错排列。</summary>
public sealed record MixedAudioSource(int SampleRate, Func<Stream, CancellationToken, Task> WriteAsync);
