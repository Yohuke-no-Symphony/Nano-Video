namespace NanoVideo.Desktop.Rigs;

internal sealed record RigChoice(Guid Id, string Label)
{
    public override string ToString() => Label;
}
