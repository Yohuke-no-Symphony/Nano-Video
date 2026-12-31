namespace NanoVideo.Core.Projects;

public sealed record RigParameterWrite(Guid TargetId, Guid ParameterId, string? Name, RigParameterKind Kind, double Value);
