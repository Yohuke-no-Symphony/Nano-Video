using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record ChapterSample(TimelineMarker Marker, int Index, VideoTime Elapsed, VideoTime Duration)
{
    public double Progress => Duration > 0 ? Math.Clamp(Elapsed / Duration, 0, 1) : 0;
}
