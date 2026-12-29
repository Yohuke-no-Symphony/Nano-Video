using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

// 在帧开始时绑定整棵合成树，异步脚本返回后仍使用同一份时间线与节点参数。
internal sealed record FramePreview(TimelineEngine Engine, TimelineMarker[] Markers, FramePropertySet? Properties,
    IReadOnlyDictionary<Guid, FlowProgram<Action<SKCanvas>>> Programs,
    IReadOnlyDictionary<FramePipeline, FramePreview>? Children, ProjectDocument Authored);
