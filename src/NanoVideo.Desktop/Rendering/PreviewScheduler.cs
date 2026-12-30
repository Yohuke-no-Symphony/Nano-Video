namespace NanoVideo.Desktop.Rendering;

// 由 UI 线程驱动。调度器只决定准备哪一帧，不操作设备时钟或 Skia 资源。
internal sealed class PreviewScheduler
{
    private readonly AdaptivePreview adaptive = new();
    private PreviewCadence cadence;
    private long last = -1;
    private int lastDivisor = 1;
    private bool lastSimplified;

    internal bool Buffered { get; private set; }
    internal bool Limited => Buffered && cadence.Limited;
    internal long Due { get; private set; } = -1;
    internal bool NeedsFullFrame => last < 0 || lastDivisor != 1 || lastSimplified;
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
        bool scalable, double recovery, out bool dueChanged)
    {
        var due = cadence.SlotAt(position);
        dueChanged = Buffered && due != Due;
        Due = due;
        var next = due;
        if (Buffered)
        {
            if (Pending is { } waiting && waiting.Slot.Index >= due)
            {
                return null;
            }
            var earliest = recovery > 0 ? cadence.SlotAt(position + recovery) : due;
            next = Math.Min(cadence.Horizon(position), Math.Max(earliest, last + 1));
        }
        var divisor = adaptive.Select(quality, Buffered, scrubbing, scalable);
        if (next == last && divisor == lastDivisor && simplified == lastSimplified)
        {
            return null;
        }
        var invalidate = simplified != lastSimplified || lastDivisor != divisor && divisor == 1 && !Buffered && !scrubbing;
        var cancelSeek = !Buffered || scrubbing || simplified != lastSimplified;
        last = next;
        lastDivisor = divisor;
        lastSimplified = simplified;
        return new(cadence.SourceFrame(next), new(next, cadence.Display), divisor, simplified,
            scalable && quality == PreviewQuality.Auto, invalidate, cancelSeek);
    }

    internal void Observe(PreviewRequest request, int divisor, double elapsed)
    {
        if (request.Adaptive)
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
        // 只替换尚未开始的过期请求。状态计算仍由渲染管线按源帧率推进。
        Pending = null;
        last = request.Slot.Index;
        return true;
    }

    internal bool NeedsRefill(double position) => Buffered && Pending is null && last < cadence.Horizon(position);
}
