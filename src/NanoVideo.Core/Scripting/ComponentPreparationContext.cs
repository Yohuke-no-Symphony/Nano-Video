using System.Text.Json.Serialization;
using NanoVideo.Core.Assets;

namespace NanoVideo.Core.Scripting;

/// <summary>Identifies the compiled version, component attachment and precomposition instance for resource preparation. Excludes frame values that change during playback.</summary>
public sealed record ComponentPreparationContext(string Version, Guid ScriptId, Guid InstanceId, Guid ObjectId, string? InstancePath)
{
    [JsonIgnore]
    public AssetReader AssetDatabase { get; internal init; } = AssetReader.Empty;
    public IReadOnlyDictionary<string, Guid> Objects { get; internal init; } = new Dictionary<string, Guid>();
}
