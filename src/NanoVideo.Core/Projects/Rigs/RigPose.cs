namespace NanoVideo.Core.Projects;

public sealed record RigPose(Guid Id, Guid RigId, Dictionary<string, PropertyValue> Values)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }
}
