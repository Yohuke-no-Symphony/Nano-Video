using VisualMusic.Core.Projects;

namespace VisualMusic.Timeline;

public sealed record ChapterSample(TimelineMarker Marker, int Index, double Elapsed, double Duration)
{
    public double Progress => Duration > 0 ? Math.Clamp(Elapsed / Duration, 0, 1) : 0;
}
