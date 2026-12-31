using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

// Binds the entire composition tree at frame start so the same timeline and node parameters remain in use after asynchronous scripts return.
internal sealed record FramePreview(TimelineEngine Engine, TimelineMarker[] Markers, FramePropertySet? Properties,
    IReadOnlyDictionary<Guid, FlowProgram<Action<SKCanvas>>> Programs,
    IReadOnlyDictionary<FramePipeline, FramePreview>? Children, ProjectDocument Authored, bool Draft = false);
