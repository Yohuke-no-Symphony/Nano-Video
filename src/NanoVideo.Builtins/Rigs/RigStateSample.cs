namespace NanoVideo.Core.Projects;

internal sealed record RigStateSample(RigState[] Path, double Entry, double Offset = 0, RigFade? Fade = null, int ExitDepth = -1,
    double? StoppedAt = null, RigPoseMix? StoppedPose = null)
{
    internal RigState State => Path[^1];

    internal double Elapsed(double clock) => State.Offset + Offset + ((StoppedAt ?? clock) - (State.SyncToSource ? 0 : Entry)) * State.Speed;
}
