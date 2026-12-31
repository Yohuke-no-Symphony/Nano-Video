namespace NanoVideo.Core.Projects;

public sealed record RigPose(Guid Id, Guid RigId, Dictionary<string, PropertyValue> Values);
