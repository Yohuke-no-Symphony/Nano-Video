namespace NanoVideo.Core.Projects;

public sealed record BlackboardEntry(Guid Id, string Name, BlackboardKind Kind, BlackboardValue Value);
