namespace NanoVideo.Core.Projects;

public sealed record RigVertex(Vector2 Position, Vector2 UV, RigWeight[] Weights)
{
    public double Opacity { get; init; } = 1;
}
