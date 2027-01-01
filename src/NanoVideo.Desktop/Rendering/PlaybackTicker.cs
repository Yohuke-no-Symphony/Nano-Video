using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PlaybackTicker
{
    private readonly DispatcherTimer fallback = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private long generation;
    private long lastTick;
    internal long LastWake { get; private set; }
    internal bool IsFallback { get; private set; }

    public PlaybackTicker()
    {
        fallback.Tick += (_, _) =>
        {
            // Obscured or minimized windows may receive no composition callbacks. Track the device clock and natural stops independently.
            if (Stopwatch.GetElapsedTime(lastTick) >= fallback.Interval)
            {
                LastWake = Stopwatch.GetTimestamp();
                IsFallback = true;
                DispatchTick();
            }
        };
    }

    public event Action? Tick;

    internal event Action<long, long>? TickCompleted;

    private void DispatchTick()
    {
        var wake = LastWake;
        Tick?.Invoke();
        TickCompleted?.Invoke(wake, Stopwatch.GetTimestamp());
    }

    public void Start(TopLevel window)
    {
        var current = ++generation;
        lastTick = Stopwatch.GetTimestamp();
        fallback.Start();
        window.RequestAnimationFrame(Frame);

        void Frame(TimeSpan timestamp)
        {
            if (generation != current)
            {
                return;
            }
            lastTick = LastWake = Stopwatch.GetTimestamp();
            IsFallback = false;
            DispatchTick();
            if (generation == current)
            {
                window.RequestAnimationFrame(Frame);
            }
        }
    }

    public void Stop()
    {
        generation++;
        fallback.Stop();
    }
}
