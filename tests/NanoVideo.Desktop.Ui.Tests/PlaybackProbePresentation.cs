using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

// The visual can outlive the probe. Detach before writing, and never block a draw on file I/O.
internal sealed class PlaybackProbePresentation : IDisposable
{
    private readonly StudioController studio;
    private readonly GpuRenderSession? session;
    private readonly GpuResourceTrace gpu = new();
    private readonly Lock gate = new();
    private readonly List<PlaybackPass> passes;
    private readonly List<(long Time, GpuResourceSnapshot Gpu, long Queued, int Threads, double GcMs)> counters = [];
    private readonly List<GpuResourceEvent> slow = [];
    private long last;
    private bool closed;

    internal PlaybackProbePresentation(StudioController studio, GpuRenderSession? session, int seconds)
    {
        this.studio = studio;
        this.session = session;
        passes = new((seconds + 2) * 120);
        studio.PresentationObserved += Record;
        if (session is not null)
        {
            session.Trace = gpu;
        }
    }

    private void Record(PlaybackPass pass)
    {
        lock (gate)
        {
            if (!closed)
            {
                passes.Add(pass);
            }
        }
    }

    internal void Sample()
    {
        lock (gate)
        {
            var now = Stopwatch.GetTimestamp();
            if (closed || last != 0 && Stopwatch.GetElapsedTime(last, now).TotalSeconds < 1)
            {
                return;
            }
            counters.Add((now, gpu.Snapshot(), ThreadPool.PendingWorkItemCount, ThreadPool.ThreadCount,
                GC.GetTotalPauseDuration().TotalMilliseconds));
            foreach (var item in gpu.RecentEvents())
            {
                if (item.Timestamp > last && item.Timestamp <= now && item.ElapsedMs >= 1)
                {
                    slow.Add(item);
                }
            }
            last = now;
        }
    }

    internal void Write(string path, long start)
    {
        double? At(long ticks) => ticks == 0 ? null : Math.Round(Stopwatch.GetElapsedTime(start, ticks).TotalMilliseconds, 3);
        WritePasses(path, start, passes);
        File.WriteAllText(path + ".resources.json", JsonSerializer.Serialize(new
        {
            start, frequency = Stopwatch.Frequency, limit = GpuRenderSession.MaxPendingFrames,
            counters = counters.Select(c => new { timeMs = At(c.Time), c.Gpu, c.Queued, c.Threads, c.GcMs }),
            slow, recent = gpu.RecentEvents(), total = gpu.Snapshot()
        }));
    }

    internal static void WritePasses(string path, long start, IEnumerable<PlaybackPass> draws)
    {
        double? At(long ticks) => ticks == 0 ? null : Math.Round(Stopwatch.GetElapsedTime(start, ticks).TotalMilliseconds, 3);
        using var output = new StreamWriter(path + ".presentation.csv");
        output.WriteLine("session,visual,generation,slot,texture,animationMs,requestedMs,renderMs,canvasMs,lockMs,acquiredMs,selectedMs,completedMs");
        foreach (var pass in draws)
        {
            var draw = pass.Draw;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{draw.Session},{pass.Visual},{draw.Generation},{draw.Slot},{draw.TextureId},{At(pass.Animation)},{At(pass.Requested)}," +
                $"{At(pass.Render)},{At(pass.Canvas)},{At(draw.LockStarted)},{At(draw.LockAcquired)},{At(draw.Selected)},{At(pass.Completed)}"));
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (closed)
            {
                return;
            }
            closed = true;
        }
        studio.PresentationObserved -= Record;
        if (session?.Trace == gpu)
        {
            session.Trace = null;
        }
    }
}
