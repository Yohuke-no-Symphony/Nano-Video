namespace NanoVideo.Media.Tests;

internal sealed class RecordingAudioOutput : IAudioOutput
{
    private bool paused = true;
    public float Gain { get; set; } = 1;
    public List<float> Samples { get; } = [];

    public (long Played, int Queued) ReadClock() =>
        paused ? (0, Samples.Count / 2) : (Samples.Count / 2, 0);

    public void Pause(bool paused) => this.paused = paused;
    public void Write(ReadOnlySpan<float> stereo) => Samples.AddRange(stereo);

    public void Dispose()
    {
    }
}
