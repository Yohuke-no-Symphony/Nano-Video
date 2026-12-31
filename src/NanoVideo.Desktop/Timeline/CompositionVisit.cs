namespace NanoVideo.Desktop.Timeline;

internal sealed record CompositionVisit(Guid TimelineId, TimelineSelection Selection, Guid[] Clips,
    TimelineSelection[] Keys, Guid? Filter, int CurveAxis, double ScrollOffset);
