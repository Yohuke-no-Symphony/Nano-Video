namespace NanoVideo.Core.Projects;

public sealed record RigState(Guid Id, string Name, Guid AnimationId)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public bool Loop { get; init; }
    public bool SyncToSource { get; init; }
    public VideoTime Offset { get; init; }
    public double Speed { get; init; } = 1;
    public Vector2? Position { get; init; }
    public RigBlendTree? BlendTree { get; init; }
    public RigStateMachine? SubMachine { get; init; }
}
