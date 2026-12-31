using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record ClipSample(Clip Clip, VideoTime LocalSeconds, VideoTime SourceSeconds, ClipTransform Transform);
