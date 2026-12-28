namespace VisualMusic.Core.Projects;

public sealed record TimelineDocument(Guid Id, string Name, string Path, int Width, int Height, FrameRate FrameRate)
{
    public TimelineSequence Sequence { get; init; } = new();
    public Guid? MasterId { get; init; }
    public ExportSettings Export { get; init; } = new();
    public VideoRange Range { get; init; } = new();
}
