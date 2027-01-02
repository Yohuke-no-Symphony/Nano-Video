using System.Diagnostics;

namespace NanoVideo.Rendering;

/// <summary>Optional bounded diagnostics for one GPU session. The trace never holds a graphics resource.</summary>
public sealed class GpuResourceTrace
{
    private const double SLOW_MS = 1;
    private readonly Lock gate = new();
    private readonly GpuResourceEvent[] events = new GpuResourceEvent[512];
    private GpuResourceSnapshot totals;

    public GpuResourceSnapshot Snapshot()
    {
        lock (gate)
        {
            return totals;
        }
    }

    public GpuResourceEvent[] RecentEvents()
    {
        lock (gate)
        {
            var count = (int)Math.Min(totals.EventCount, events.Length);
            var result = new GpuResourceEvent[count];
            for (var i = 0; i < count; i++)
            {
                result[i] = events[(totals.EventCount - count + i) % events.Length];
            }
            return result;
        }
    }

    internal void Pool(long budget, long cached)
    {
        lock (gate)
        {
            totals.BudgetBytes = budget;
            totals.CachedBytes = cached;
        }
    }

    internal long Rent(int bytes, bool reused)
    {
        lock (gate)
        {
            totals.ActiveBytes += bytes;
            totals.PeakActiveBytes = Math.Max(totals.PeakActiveBytes, totals.ActiveBytes);
            if (reused)
            {
                totals.Reuses++;
            }
            return ++totals.Rents;
        }
    }

    internal void Returned(long id, int bytes, long start, bool published)
    {
        var end = Stopwatch.GetTimestamp();
        var elapsed = Milliseconds(start, end);
        lock (gate)
        {
            totals.Returns++;
            totals.ActiveBytes -= bytes;
            totals.ReturnMs += elapsed;
            if (published || elapsed >= SLOW_MS)
            {
                Record(new(end, "return", id, elapsed, 1));
            }
        }
    }

    internal void Window(long id, bool borrow)
    {
        lock (gate)
        {
            if (borrow)
            {
                totals.WindowBorrows++;
            }
            else
            {
                totals.WindowReleases++;
            }
            Record(new(Stopwatch.GetTimestamp(), borrow ? "borrow" : "release", id, 0, 1));
        }
    }

    internal void Submitted(bool pending)
    {
        lock (gate)
        {
            if (pending)
            {
                totals.AsyncSubmissions++;
                totals.PendingSignals++;
                totals.PeakSignals = Math.Max(totals.PeakSignals, totals.PendingSignals);
            }
            else
            {
                totals.SyncSubmissions++;
            }
        }
    }

    internal void Completed()
    {
        lock (gate)
        {
            totals.PendingSignals--;
        }
    }

    internal void Waited(long start, bool pool)
    {
        var end = Stopwatch.GetTimestamp();
        var elapsed = Milliseconds(start, end);
        lock (gate)
        {
            if (pool)
            {
                totals.PoolWaitMs += elapsed;
            }
            else
            {
                totals.ContextWaitMs += elapsed;
            }
            if (elapsed >= SLOW_MS)
            {
                Record(new(end, pool ? "pool" : "context", 0, elapsed, 1));
            }
        }
    }

    internal void Drained(long start, int count)
    {
        var end = Stopwatch.GetTimestamp();
        var elapsed = Milliseconds(start, end);
        lock (gate)
        {
            totals.DrainMs += elapsed;
            totals.DrainBatches++;
            totals.DrainedPictures += count;
            totals.MaxDrainBatch = Math.Max(totals.MaxDrainBatch, count);
            if (elapsed >= SLOW_MS)
            {
                Record(new(end, "drain", 0, elapsed, count));
            }
        }
    }

    private static double Milliseconds(long start, long end) => (end - start) * 1000d / Stopwatch.Frequency;

    private void Record(GpuResourceEvent sample) => events[totals.EventCount++ % events.Length] = sample;
}
