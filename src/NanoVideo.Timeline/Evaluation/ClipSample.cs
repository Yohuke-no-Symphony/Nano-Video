using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record ClipSample(Clip Clip, double LocalSeconds, double SourceSeconds, ClipTransform Transform);
