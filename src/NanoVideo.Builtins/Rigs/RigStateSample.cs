namespace NanoVideo.Core.Projects;

internal sealed record RigStateSample(RigState State, RigAnimation Motion, double Entry, double Fade)
{
    public double Time(double clock)
    {
        var time = State.Offset + (State.SyncToSource ? clock : clock - Entry) * State.Speed;
        return State.Loop ? time % Motion.Duration : Math.Clamp(time, 0, Motion.Duration);
    }
}
