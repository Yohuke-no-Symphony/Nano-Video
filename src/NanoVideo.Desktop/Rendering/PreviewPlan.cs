namespace NanoVideo.Desktop.Rendering;

internal readonly record struct PreviewPlan(long SourceFrame, PreviewSlot Slot, int Divisor, bool Simplified,
    bool Adaptive, bool Invalidate, bool CancelSeek);
