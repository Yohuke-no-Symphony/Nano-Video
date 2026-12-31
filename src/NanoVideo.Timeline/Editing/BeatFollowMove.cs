using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed record BeatFollowMove(string Name, VideoTime Before, VideoTime After);
