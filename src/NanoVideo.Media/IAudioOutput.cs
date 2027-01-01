namespace NanoVideo.Media;

internal interface IAudioOutput : IDisposable
{
    float Gain { get; set; }
    (long Played, int Queued) ReadClock();
    void Write(ReadOnlySpan<float> stereo);
    void Pause(bool paused);
}
