namespace NanoVideo.Core.Projects;

internal sealed record RigFade(RigTransition Transition, RigStateSample From, double Duration, RigPoseMix? Interrupted)
{
    internal double Weight(double elapsed)
    {
        var t = Math.Clamp(elapsed / Duration, 0, 1);
        return Transition.Linear ? t : t * t * (3 - 2 * t);
    }
}
