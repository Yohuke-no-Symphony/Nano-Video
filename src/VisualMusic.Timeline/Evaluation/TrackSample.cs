using VisualMusic.Core.Projects;

namespace VisualMusic.Timeline;

public sealed record TrackSample(Track Track, ClipSample[] Clips, Transition? Transition, double Progress, ClipTransform Transform);
