using VisualMusic.Core.Projects;

namespace VisualMusic.Timeline;

public sealed record TimelineSample(double Seconds, TrackSample[] Tracks, ChapterSample? Chapter);
