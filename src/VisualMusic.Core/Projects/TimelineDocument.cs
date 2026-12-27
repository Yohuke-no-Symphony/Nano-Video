using VisualMusic.Core.Graph;

namespace VisualMusic.Core.Projects;

public sealed record TimelineDocument(Guid Id, string Name, string Path, int Width, int Height, FrameRate FrameRate)
{
    public TimelineTrack[] Tracks { get; init; } = [];
    public Guid? MasterId { get; init; }
    public NodeGraph? Graph { get; init; }
    public SceneDefinition[] Scenes { get; init; } = [];
    public ExportSettings Export { get; init; } = new();
    public VideoRange Range { get; init; } = new();
}
