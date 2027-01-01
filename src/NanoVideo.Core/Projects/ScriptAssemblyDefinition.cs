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

    [JsonPropertyName("overrideReferences")]
    public bool? OverrideReferences { get; init; }

    [JsonIgnore]
    public bool UsesExplicitLibraries => OverrideReferences ?? PrecompiledReferences.Length != 0;

    [JsonPropertyName("enableAvalonia")]
    public bool EnableAvalonia { get; init; }

    [JsonPropertyName("includePlatforms")]
    public string[] IncludePlatforms { get; init; } = [];

    [JsonPropertyName("precompiledReferences")]
    public string[] PrecompiledReferences { get; init; } = [];
}
