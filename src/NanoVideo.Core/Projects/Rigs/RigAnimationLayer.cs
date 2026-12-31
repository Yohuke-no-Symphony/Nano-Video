namespace NanoVideo.Core.Projects;

public sealed record RigAnimationLayer(Guid Id, string Name, Guid InitialState, RigState[] States, RigTransition[] Transitions)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public bool Muted { get; init; }
    public bool Additive { get; init; }
    public double Weight { get; init; } = 1;
    public RigLayerMode Mode { get; init; }
    public Guid? MaskId { get; init; }
    public Vector2? EntryPosition { get; init; }
    public Vector2? AnyPosition { get; init; }
    public Vector2? ExitPosition { get; init; }
}
