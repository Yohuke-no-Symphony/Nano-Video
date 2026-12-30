using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PlaybackTicker
{
    private readonly DispatcherTimer fallback = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private long generation;
    private long lastTick;

    public PlaybackTicker()
    {
        fallback.Tick += (_, _) =>
        {
            // 窗口被遮挡或最小化时可能没有合成回调。仍需跟进设备时钟及自然停播。
            if (Stopwatch.GetElapsedTime(lastTick) >= fallback.Interval)
            {
                Tick?.Invoke();
            }
        };
    }

    public event Action? Tick;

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
            lastTick = Stopwatch.GetTimestamp();
            Tick?.Invoke();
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
