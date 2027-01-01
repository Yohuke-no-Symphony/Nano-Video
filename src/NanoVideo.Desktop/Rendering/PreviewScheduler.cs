namespace NanoVideo.Desktop.Rendering;

// Each selector has a single owner. The display and producer share only the thread-safe adaptive policy.
internal sealed class PreviewScheduler
{
    private readonly AdaptivePreview adaptive;
    private PreviewCadence cadence;
    private long last = -1;
    private int lastDivisor = 1;
    private bool lastSimplified;
    private bool lastExact;
    private bool fullPlayback;
    private double previousCost;

    internal bool Buffered { get; private set; }
    internal bool Limited => Buffered && cadence.Limited;
    internal long Due { get; private set; } = -1;
    internal PreviewRequest? Pending { get; set; }
    internal event Action? Invalidated;

    internal PreviewScheduler() : this(new AdaptivePreview())
    {
    }

    private PreviewScheduler(AdaptivePreview adaptive)
    {
        this.adaptive = adaptive;
    }

    internal PreviewScheduler ContinuePlayback()
    {
        if (!Buffered || Pending.HasValue)
        {
            throw new InvalidOperationException("Hand off playback only after draining the current selection.");
        }
        return new(adaptive)
        {
            cadence = cadence, Buffered = true, last = last, lastDivisor = lastDivisor,
            lastSimplified = lastSimplified, previousCost = previousCost
        };
    }

    internal bool TrackDisplay(double position)
    {
        var previous = Due;
        Due = cadence.SlotAt(position);
        return Due != previous;
    }

    internal bool Configure(PreviewCadence next, bool buffered)
    {
        var changed = Buffered != buffered || buffered && cadence != next;
        cadence = next;
        Buffered = buffered;
        if (changed)
        {
            Invalidate();
        }
        return changed;
    }

    internal void Invalidate()
    {
        Invalidated?.Invoke();
        last = Due = -1;
        fullPlayback = false;
        previousCost = 0;
        Pending?.Sample?.MarkDiscarded("invalidated");
        Pending = null;
    }

    internal void Reset()
    {
        Invalidate();
        Buffered = false;
        lastDivisor = 1;
        lastSimplified = false;
        adaptive.Reset();
    }

    internal void ResetQuality() => adaptive.Reset();

    internal PreviewPlan? Select(double position, PreviewQuality quality, bool scrubbing, bool simplified,
        double recovery, out bool dueChanged, bool priming = false, bool refill = false)
    {
        var due = cadence.SlotAt(position);
        // A producer can advance the lead using a newer audio reading before the next UI tick.
        // Leave that tick's position and editor notifications for the normal display path.
        dueChanged = Buffered && !refill && due != Due;
        if (!refill)
        {
            Due = due;
        }
        var next = due;
        fullPlayback = Buffered && !priming && !scrubbing && !simplified && quality == PreviewQuality.Full;
        if (Buffered)
        {
            if (Pending is { } waiting && waiting.Slot.Index >= due)
            {
                return null;
            }
            var earliest = recovery > 0 ? cadence.SlotAt(position + recovery) : due;
            next = Math.Min(cadence.Horizon(position, fullPlayback), Math.Max(earliest, last + 1));
        }
        var divisor = adaptive.Select(quality, Buffered, scrubbing);
        var exact = !Buffered && (!scrubbing || divisor == 1 && !simplified);
        if (next == last && divisor == lastDivisor && simplified == lastSimplified && exact == lastExact)
        {
            return null;
        }
        var invalidate = last >= 0 && (simplified != lastSimplified || exact != lastExact ||
            !Buffered && lastDivisor != divisor);
        var cancelSeek = !Buffered || scrubbing || simplified != lastSimplified;
        last = next;
        lastDivisor = divisor;
        lastSimplified = simplified;
        lastExact = exact;
        return new(cadence.SourceFrame(next), new(next, cadence.Display), divisor, simplified, exact,
            Buffered && !scrubbing && quality == PreviewQuality.Auto, invalidate, cancelSeek);
    }

    internal void Observe(PreviewRequest request, int divisor, double elapsed)
    {
        if (request.Adaptive && request.Requested != 0)
        {
            adaptive.Observe(divisor, elapsed, request.Slot.Interval);
        }
    }

    internal double? RecoveryDelay(PreviewSlot slot, double position, double elapsed)
    {
        if (!Buffered)
        {
            return null;
        }
        // A single stall need not cost a second batch of frames. Repeated slow evaluations
        // still move the recovery target forward by their actual production cost.
        var delay = fullPlayback && previousCost > 0 ? Math.Min(previousCost, elapsed) : elapsed;
        previousCost = elapsed;
        if (slot.Index >= cadence.SlotAt(position) ||
            Pending is { } queued && queued.Slot.Index >= cadence.SlotAt(position + delay))
        {
            return null;
        }
        // Replace only pending requests. The pipeline advances state at the source frame rate.
        Pending?.Sample?.MarkDiscarded("recovery");
        Pending = null;
        last = slot.Index;
        return delay;
    }

    internal bool NeedsRefill(double position) =>
        Buffered && Pending is null && last < cadence.Horizon(position, fullPlayback);
}
