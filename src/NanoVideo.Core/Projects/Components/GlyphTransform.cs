namespace NanoVideo.Core.Projects;

public readonly record struct GlyphTransform(Vector2 Offset, double Rotation, Vector2 Scale, double Opacity)
{
    public static GlyphTransform Identity => new(default, 0, new(1, 1), 1);
}
