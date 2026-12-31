namespace NanoVideo.Desktop.Rendering;

// The UI thread drives frame selection. The scheduler does not manage the device clock or Skia resources.
internal sealed class PreviewScheduler
{
    private readonly AdaptivePreview adaptive = new();
    private PreviewCadence cadence;
    private long last = -1;
    private int lastDivisor = 1;
    private bool lastSimplified;
    private bool lastExact;
    private bool fullPlayback;

    internal bool Buffered { get; private set; }
    internal bool Limited => Buffered && cadence.Limited;
    internal long Due { get; private set; } = -1;
    internal PreviewRequest? Pending { get; set; }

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
        last = Due = -1;
        fullPlayback = false;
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
        double recovery, out bool dueChanged, bool priming = false)
    {
        var due = cadence.SlotAt(position);
        dueChanged = Buffered && due != Due;
        Due = due;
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

    internal bool NeedsRecovery(PreviewRequest request, double position)
    {
        if (!Buffered || request.Slot.Index >= cadence.SlotAt(position))
        {
            return false;
        }
        // Replace only pending requests. The pipeline advances state at the source frame rate.
        Pending = null;
        last = request.Slot.Index;
        return true;
    }

    internal bool NeedsRefill(double position) =>
        Buffered && Pending is null && last < cadence.Horizon(position, fullPlayback);
}
