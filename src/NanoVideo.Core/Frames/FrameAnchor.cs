using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Frames;

public readonly record struct FrameAnchor(float X, float Y)
{
    // Legacy drawing scripts rely on float coordinates. Vector ports accept the entire focus point.
    public static implicit operator Vector2(FrameAnchor value) => new(value.X, value.Y);
}
