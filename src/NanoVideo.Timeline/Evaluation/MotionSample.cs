using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

internal readonly record struct MotionSample(Vector2 Offset, Vector2 Amplitude, double Phase, double Stagger,
    double Rotation, Vector2 Scale, double Opacity)
{
    public GlyphTransform At(int index) =>
        new(Offset + Amplitude * Math.Sin(Math.Tau * (Phase - index * Stagger)), Rotation, Scale, Opacity);
}
