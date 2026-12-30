namespace NanoVideo.Core.Projects;

public sealed record MidiContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Midi;
}
