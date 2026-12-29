using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed record ProjectFile(string Path, ProjectDocument Document)
{
    public string DirectoryPath => System.IO.Path.GetDirectoryName(Path)!;
    [System.Text.Json.Serialization.JsonIgnore]
    public string? ManifestRevision { get; init; }
}
