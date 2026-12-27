namespace VisualMusic.Core.Projects;

public sealed record SceneDefinition(Guid Id, string Title, double StartSeconds)
{
    public Guid? ImageId { get; init; }
    public float AnchorX { get; init; } = .5f;
    public float AnchorY { get; init; } = .5f;
    public float StartZoom { get; init; } = 1;
    public float EndZoom { get; init; } = 1;
    public float PanX { get; init; }
    public float PanY { get; init; }
    public double TransitionSeconds { get; init; } = .6;
    public bool CenteredTransition { get; init; }
    public float Drift { get; init; }
    public int Variant { get; init; }
}
