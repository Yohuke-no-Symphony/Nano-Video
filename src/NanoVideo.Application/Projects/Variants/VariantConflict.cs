namespace NanoVideo.Application.Projects;

public sealed record VariantConflict(string Id, string Path, Guid? ObjectId, VariantConflictKind Kind,
    string? Base, string? Local, string? Source, Guid[] Targets);
