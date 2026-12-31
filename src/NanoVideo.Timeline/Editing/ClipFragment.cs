using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

internal sealed record ClipFragment(Guid Original, Guid Additional, VideoTime Start, Dictionary<Guid, Guid> Objects);
