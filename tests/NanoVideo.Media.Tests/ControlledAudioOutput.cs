namespace NanoVideo.Media.Tests;

internal sealed class ControlledAudioOutput : IAudioOutput
{
    private long submitted;
    private long played;
    private bool paused = true;
    private volatile bool disconnected;
    private readonly Lock gate = new();

    public float Gain { get; set; } = 1;
    public float StartingGain { get; private set; }

    public int Queued
    {
        get
        {
            lock (gate)
            {
                return checked((int)(submitted - played));
            }
        }
    }

    public void Advance(int frames)
    {
        lock (gate)
        {
            if (!paused)
            {
                played = Math.Min(submitted, played + frames);
            }
        }
    }

    public void Disconnect() => disconnected = true;

    public (long Played, int Queued) ReadClock()
    {
        if (disconnected)
        {
            throw new IOException("音频设备已断开");
        }
        lock (gate)
        {
            return (played, Queued);
        }
    }

    public void Write(ReadOnlySpan<float> stereo)
    {
        lock (gate)
        {
            submitted += stereo.Length / 2;
            Assert.InRange(Queued, 1, 12000);
        }
    }

    internal Action? Pausing { get; init; }

    public void Pause(bool value)
    {
        if (value)
        {
            Pausing?.Invoke();
        }
        lock (gate)
        {
            if (!value)
            {
                StartingGain = Gain;
            }
            paused = value;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            played = submitted = 0;
            paused = true;
        }
    }
}
