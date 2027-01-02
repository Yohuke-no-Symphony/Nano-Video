using System.Diagnostics;

namespace NanoVideo.Desktop.Rendering;

// Owned by a single compositor visual. The audio clock can cross a slot between
// invalidation and canvas acquisition, so only the actual draw confirms a slot.
internal sealed class PlaybackRedraw
{
    private long? drawn;
    private long requestedSlot;
    private double delay;

    internal long RequestedAt { get; private set; }

    internal void Reset()
    {
        drawn = null;
        RequestedAt = 0;
        delay = 0;
    }

    internal double Lead(double interval)
    {
        // Until the first canvas arrives, allow one full refresh of lead. Keep a
        // decaying high watermark to handle variable compositor latency.
        return delay == 0 ? interval : Math.Min(interval, delay);
    }

    internal bool Request(long slot, bool dueSoon, long now)
    {
        if (RequestedAt != 0 && requestedSlot == slot || drawn == slot && !dueSoon)
        {
            return false;
        }
        requestedSlot = slot;
        RequestedAt = now;
        return true;
    }

    internal void Drawn(long? slot, long now)
    {
        if (RequestedAt != 0)
        {
            var elapsed = Stopwatch.GetElapsedTime(RequestedAt, now).TotalSeconds;
            delay = Math.Max(elapsed, delay * .98);
        }
        // A missing canvas or an expired generation did not present the requested slot.
        drawn = slot;
        RequestedAt = 0;
    }
}
