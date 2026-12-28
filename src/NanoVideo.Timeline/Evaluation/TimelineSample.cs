using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record TimelineSample(double Seconds, TrackSample[] Tracks, ChapterSample? Chapter);
