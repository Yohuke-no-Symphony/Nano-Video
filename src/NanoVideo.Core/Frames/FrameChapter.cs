using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Frames;

public sealed record FrameChapter(int Index, string Title, VideoTime ElapsedSeconds, VideoTime DurationSeconds)
{
    public double Progress => DurationSeconds > 0 ? Math.Clamp(ElapsedSeconds / DurationSeconds, 0, 1) : 0;
}
