using NanoVideo.Core.Frames;

namespace NanoVideo.Export;

// The producer owns a bounded ring. Each texture is valid through completion of the corresponding synchronous write.
internal sealed record GpuFrameSource(nint Device, ExportBufferPlan Plan, Func<FrameContext, CancellationToken, Task<nint>> Render);
