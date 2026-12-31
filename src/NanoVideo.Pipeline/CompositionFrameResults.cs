using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

// A nested pipeline can appear several times in one frame at different source times. The inspector retrieves each result by clip path.
internal sealed record CompositionFrameResults(FramePreview? Preview, VideoTime Seconds,
    IReadOnlyDictionary<PropertyReference, PropertyResult>? Drivers,
    IReadOnlyDictionary<Guid, CompositionFrameResults>? Children,
    IReadOnlyDictionary<Guid, RigFrame>? Rigs = null);
