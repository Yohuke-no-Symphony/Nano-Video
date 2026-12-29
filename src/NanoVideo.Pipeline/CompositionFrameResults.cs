using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

// 一份子管线可在同一帧以不同的源时间多次出现，检查器必须按片段路径取回这一次的值。
internal sealed record CompositionFrameResults(FramePreview? Preview, double Seconds,
    IReadOnlyDictionary<PropertyReference, PropertyResult>? Drivers,
    IReadOnlyDictionary<Guid, CompositionFrameResults>? Children);
