namespace NanoVideo.Core.Projects;

public sealed record RigAnimation(Guid Id, Guid RigId, double Duration, AnimationCurve[] Curves);
