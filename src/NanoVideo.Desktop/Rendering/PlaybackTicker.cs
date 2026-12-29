using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Threading;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PlaybackTicker
{
    private readonly DispatcherTimer fallback = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private long generation;
    private long lastTick;
    private double latency = 1d / 60;
    private double interval = 1d / 60;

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
            var now = Stopwatch.GetTimestamp();
            var elapsed = Stopwatch.GetElapsedTime(lastTick, now);
            if (elapsed < fallback.Interval)
            {
                interval += (elapsed.TotalSeconds - interval) / 8;
            }
            lastTick = now;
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

    public long FrameAt(double seconds, double duration, FrameRate rate, bool predict)
    {
        var target = predict ? PredictedTime(seconds, rate.Denominator / (double)rate.Numerator) : seconds;
        var index = (long)Math.Floor(Math.BitIncrement(target * rate.Numerator / rate.Denominator));
        // 素材和片段都采用左闭右开的时间区间。片尾暂停、预取最后一帧时不生成额外空帧。
        var limit = (long)Math.Ceiling(duration * rate.Numerator / rate.Denominator) - 1;
        return Math.Clamp(index, 0, Math.Max(0, limit));
    }

    private double PredictedTime(double seconds, double frameSeconds)
    {
        // 刷新比视频快时，在目标帧区间的中央附近完成绘制，为时钟抖动预留前后余量。
        var margin = Math.Max(0, frameSeconds - interval) * .5;
        return seconds + Math.Max(0, Volatile.Read(ref latency) - margin);
    }

    public void Observe(long requested)
    {
        var elapsed = Stopwatch.GetElapsedTime(requested);
        if (elapsed < fallback.Interval)
        {
            var previous = Volatile.Read(ref latency);
            Volatile.Write(ref latency, previous + (elapsed.TotalSeconds - previous) / 8);
        }
    }
}
