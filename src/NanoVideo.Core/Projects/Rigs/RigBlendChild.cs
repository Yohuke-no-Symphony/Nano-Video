namespace NanoVideo.Core.Projects;

public sealed record RigBlendChild(Guid AnimationId)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public Vector2 Position { get; init; }
    public double Threshold { get; init; }
    public Guid ParameterId { get; init; }
    public double Speed { get; init; } = 1;
    public VideoTime Offset { get; init; }
    public RigBlendTree? BlendTree { get; init; }
}
