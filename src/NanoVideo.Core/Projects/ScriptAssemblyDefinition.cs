using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record ScriptAssemblyDefinition
{
    [JsonPropertyName("name")]
    public string Name { get; init; } = "";

    [JsonPropertyName("references")]
    public string[] References { get; init; } = [];

    [JsonPropertyName("autoReferenced")]
    public bool AutoReferenced { get; init; } = true;

    [JsonPropertyName("includePlatforms")]
    public string[] IncludePlatforms { get; init; } = [];

    [JsonPropertyName("precompiledReferences")]
    public string[] PrecompiledReferences { get; init; } = [];
}
