namespace NanoVideo.Media;

internal interface IAudioOutput : IDisposable
{
    (long Played, int Queued) ReadClock();
    void Write(ReadOnlySpan<float> stereo);
    void Pause(bool paused);
}
