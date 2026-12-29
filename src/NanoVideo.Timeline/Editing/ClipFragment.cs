namespace NanoVideo.Timeline;

internal sealed record ClipFragment(Guid Original, Guid Additional, double Start, Dictionary<Guid, Guid> Objects);
