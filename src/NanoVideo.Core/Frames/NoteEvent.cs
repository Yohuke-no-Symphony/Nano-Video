using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Frames;

public sealed record NoteEvent(VideoTime Start, VideoTime End, int Track, int Pitch, float Velocity)
{
    public bool IsActive(VideoTime time) => Start <= time && time < End;
}
