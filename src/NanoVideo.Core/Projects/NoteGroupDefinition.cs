namespace NanoVideo.Core.Projects;

public sealed record NoteGroupDefinition(Guid Id, string Name)
{
    public uint Color { get; init; }
    public int MinimumColumns { get; init; }
    public string[] MatchNames { get; init; } = [];
}
