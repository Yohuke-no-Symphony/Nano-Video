namespace NanoVideo.Core.Projects;

internal sealed record RigStateSample(RigState[] Path, VideoTime Entry, VideoTime Offset = default, RigFade? Fade = null, int ExitDepth = -1,
    VideoTime? StoppedAt = null, RigPoseMix? StoppedPose = null)
{
    internal RigState State => Path[^1];

    internal VideoTime Elapsed(VideoTime clock) => State.Offset + Offset + ((StoppedAt ?? clock) - (State.SyncToSource ? 0 : Entry)) * State.Speed;
}
