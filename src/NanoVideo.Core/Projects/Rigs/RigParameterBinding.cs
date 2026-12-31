namespace NanoVideo.Core.Projects;

public sealed record RigParameterBinding(Guid ParameterId, RigParameterSource Source, double Value = 0)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public Keyframe[] Keys { get; init; } = [];
    public Guid SourceId { get; init; }
    public string Output { get; init; } = "";
}
