namespace VisualMusic.Core.Frames;

public sealed record FrameChapter(int Index, string Title, double ElapsedSeconds, double DurationSeconds)
{
    public double Progress => DurationSeconds > 0 ? Math.Clamp(ElapsedSeconds / DurationSeconds, 0, 1) : 0;
}
