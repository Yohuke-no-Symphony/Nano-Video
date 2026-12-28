namespace VisualMusic.Desktop.Timeline;

internal readonly record struct TimelineSelection(Guid? TrackId = null, Guid? ClipId = null, Guid? EffectId = null,
    Guid? TransitionId = null, Guid? MarkerId = null, string? Property = null, double? KeyTime = null);
