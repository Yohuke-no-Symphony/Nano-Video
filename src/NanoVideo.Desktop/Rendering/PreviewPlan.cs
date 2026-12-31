namespace NanoVideo.Desktop.Rendering;

internal readonly record struct PreviewPlan(long SourceFrame, PreviewSlot Slot, int OutputDivisor, bool Simplified, bool Exact,
    bool Adaptive, bool Invalidate, bool CancelSeek);
