using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal readonly record struct TimelineSelection(Guid? TrackId = null, Guid? ClipId = null, Guid? EffectId = null,
    Guid? TransitionId = null, Guid? MarkerId = null, string? Property = null, VideoTime? KeyTime = null)
{
    internal KeyframeAddress Address => new(new(EffectId ?? ClipId ?? TrackId!.Value, Property!), KeyTime!.Value);
}
