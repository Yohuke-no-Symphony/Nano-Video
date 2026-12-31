namespace NanoVideo.Core.Projects;

public sealed record RigCondition(Guid ParameterId, RigComparison Comparison, double Value = 0)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }
}
