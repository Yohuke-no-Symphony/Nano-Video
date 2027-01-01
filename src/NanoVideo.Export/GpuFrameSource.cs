using NanoVideo.Core.Frames;

namespace NanoVideo.Export;

// The producer owns the ring, including an extra slot while queued conversion retains the preceding input.
internal sealed record GpuFrameSource(nint Device, ExportBufferPlan Plan,
    Func<FrameContext, CancellationToken, Task<(nint Texture, Task Ready)>> Render, bool QueueConversion = false);
