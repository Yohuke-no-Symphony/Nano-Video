using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record KeyframeSample(KeyframeAddress Address, Keyframe Key, VideoTime Position);
