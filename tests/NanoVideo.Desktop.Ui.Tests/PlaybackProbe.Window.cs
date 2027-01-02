using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using NanoVideo.Desktop.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    // Keep the same visual and canvas acquisition path but remove the editor, project, GPU producer and audio.
    private static int MeasureWindow(int seconds)
    {
        ConfigureProbeApp();
        using var activity = OperatingSystem.IsMacOS() ? new PlaybackProbeActivity(false) : null;
        using var timeout = new CancellationTokenSource();
        var view = new SkiaFrameView { Width = 895, Height = 415 };
        var window = new Window
        {
            Width = 1512, Height = 920, ShowActivated = false, CanResize = false, Content = view
        };
        window.Closed += (_, _) => timeout.Cancel();
        var draws = new ConcurrentQueue<PlaybackPass>();
        var session = Guid.NewGuid();
        var start = Stopwatch.GetTimestamp();
        long lastDraw = 0;
        long alerted = 0;
        using var heartbeat = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_DISPATCH_ALERT") == "1"
            ? new Timer(_ =>
            {
                var last = Volatile.Read(ref lastDraw);
                if (last != 0 && Stopwatch.GetElapsedTime(last).TotalMilliseconds >= 200 &&
                    Volatile.Read(ref lastDraw) == last && Interlocked.Exchange(ref alerted, last) != last)
                {
                    Console.Error.WriteLine($"Window delay {Environment.ProcessId} {DateTimeOffset.UtcNow:O}");
                }
            }, null, 50, 50) : null;
        long Slot(long now) => (long)(Stopwatch.GetElapsedTime(start, now).TotalSeconds * FPS);
        view.PresentFrame(new(3840, 2160), (canvas, _) =>
        {
            var now = Stopwatch.GetTimestamp();
            var slot = Slot(now);
            canvas.DrawColor(new SKColor(16, 48, (byte)(96 + slot % 32)));
            return new(session, 1, slot, 0, 0, 0, now);
        }, null, lead =>
        {
            var now = Stopwatch.GetTimestamp();
            var slot = Slot(now);
            return (slot, Slot(now + (long)(lead * Stopwatch.Frequency)) > slot);
        }, pass =>
        {
            draws.Enqueue(pass);
            Volatile.Write(ref lastDraw, pass.Completed);
        });
        window.Show();
        var scale = window.RenderScaling;
        // Wake the Win32 message pump even when the compositor runs without UI events.
        using var stop = DispatcherTimer.RunOnce(window.Close, TimeSpan.FromSeconds(seconds + 1.25));
        Dispatcher.UIThread.MainLoop(timeout.Token);
        if (window.IsVisible)
        {
            window.Close();
        }
        var snapshot = draws.ToArray();
        if (Environment.GetEnvironmentVariable("NANOVIDEO_PLAYBACK_EVIDENCE") is { Length: > 0 } path)
        {
            Directory.CreateDirectory(path);
            PlaybackProbePresentation.WritePasses(Path.Combine(path, "Window"), start, snapshot);
        }
        var measured = snapshot.Where(p => p.Draw.Slot >= FPS && p.Draw.Slot < (seconds + 1) * FPS)
            .DistinctBy(p => p.Draw.Slot).ToArray();
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            phase = "window-only", seconds, scale, composition = WindowsComposition,
            expected = seconds * FPS, drawn = measured.Length,
            frameGapMs = Distribution(measured.Zip(measured.Skip(1), (a, b) => Milliseconds(a.Completed, b.Completed))),
            requestToRenderMs = Distribution(measured.Where(p => p.Requested != 0).Select(p => Milliseconds(p.Requested, p.Render)))
        }));
        return measured.Length > 0 && Stopwatch.GetElapsedTime(start).TotalSeconds >= seconds + 1 ? 0 : 1;
    }
}
