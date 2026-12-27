namespace VisualMusic.Core.Frames;

public sealed record NoteEvent(double Start, double End, int Track, int Pitch, float Velocity)
{
    public bool IsActive(double time) => Start <= time && time < End;
}
