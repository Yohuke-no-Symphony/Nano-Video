namespace NanoVideo.Rendering.Effects;

public sealed record NoteGroupStyle
{
    public uint[] AdditionalColors { get; init; } = [];
    public int LabelRows { get; init; }
    public bool HideFinished { get; init; }
}
