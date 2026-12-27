namespace VisualMusic.Core.Projects;

public sealed record FileReference(Guid Id, string Path)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public string? Revision { get; init; }
}
