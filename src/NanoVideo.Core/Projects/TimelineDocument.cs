namespace NanoVideo.Core.Projects;

public sealed record TimelineDocument(Guid Id, string Name, string Path, int Width, int Height, FrameRate FrameRate)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CompositionVariant? Variant { get; init; }
    public TimelineSequence Sequence { get; init; } = new();
    public Guid? MasterId { get; init; }
    public ExportSettings Export { get; init; } = new();
    public VideoRange Range { get; init; } = new();
}
