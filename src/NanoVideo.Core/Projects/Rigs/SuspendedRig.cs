namespace NanoVideo.Core.Projects;

public sealed record SuspendedRig(RigInstance Instance, VideoTime SourceIn, double Speed, AnimationCurve[] Curves,
    Dictionary<string, PropertyDriver[]> Drivers, Dictionary<string, PropertyBake[]> Bakes);
