using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

internal sealed class SystemAudioOutput : IAudioOutput
{
    private readonly NativeAudioOutput device = new();

    public float Gain
    {
        get => device.Gain;
        set => device.Gain = value;
    }

    public (long Played, int Queued) ReadClock() => device.ReadClock();

    public void Write(ReadOnlySpan<float> stereo) => device.Write(stereo);

    public void Pause(bool paused) => device.Pause(paused);

    public void Dispose() => device.Dispose();
}
