namespace NanoVideo.Core.Projects;

internal sealed record RigCheckpoint(RigStateSample[] Samples, Dictionary<Guid, double> Parameters,
    Dictionary<Guid, double> Scripts, HashSet<Guid> High);
