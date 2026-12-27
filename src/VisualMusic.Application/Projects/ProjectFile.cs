using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

public sealed record ProjectFile(string Path, ProjectDocument Document)
{
    public string DirectoryPath => System.IO.Path.GetDirectoryName(Path)!;
}
