using VisualMusic.Core.Projects;

namespace VisualMusic.Timeline;

public sealed record ClipSample(Clip Clip, double LocalSeconds, double SourceSeconds, ClipTransform Transform);
