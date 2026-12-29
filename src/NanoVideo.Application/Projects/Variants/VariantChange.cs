namespace NanoVideo.Application.Projects;

public sealed record VariantChange(string Id, string Path, Guid? ObjectId, bool Automatic, bool Conflict)
{
    public string? Base { get; init; }
    public string? Local { get; init; }
    public string? Source { get; init; }
}
