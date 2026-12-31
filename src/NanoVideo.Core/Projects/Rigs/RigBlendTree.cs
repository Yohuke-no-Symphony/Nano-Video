namespace NanoVideo.Core.Projects;

public sealed record RigBlendTree(RigBlendMode Mode, RigBlendChild[] Children)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public Guid ParameterX { get; init; }
    public Guid ParameterY { get; init; }
    public bool SyncPhase { get; init; } = true;
    public bool Normalize { get; init; } = true;
}
