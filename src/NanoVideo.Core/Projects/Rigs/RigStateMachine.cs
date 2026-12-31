namespace NanoVideo.Core.Projects;

public sealed record RigStateMachine(Guid InitialState, RigState[] States, RigTransition[] Transitions)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public Vector2? EntryPosition { get; init; }
    public Vector2? AnyPosition { get; init; }
    public Vector2? ExitPosition { get; init; }
}
