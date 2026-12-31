namespace NanoVideo.Core.Projects;

public sealed record RigAnimator(Guid Id, Guid RigId, double Duration, RigAnimationLayer[] Layers)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public const string TYPE_ID = "NanoVideo.RigAnimator";
    public RigParameter[] Parameters { get; init; } = [];
}
