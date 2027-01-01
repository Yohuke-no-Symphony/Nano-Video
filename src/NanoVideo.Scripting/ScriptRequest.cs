using System.Text.Json.Serialization;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

internal sealed record ScriptRequest(string Source, FrameContext Frame, double Energy,
    IReadOnlyDictionary<string, double>? Inputs = null, IReadOnlyDictionary<string, float[]>? Series = null,
    ScriptArtifact? Artifact = null, Guid? ScriptId = null, long Revision = 0, string? LanguageId = null,
    IReadOnlyDictionary<string, Vector2>? Vectors = null, ComponentInputs? Component = null,
    EditorSnapshot? Editor = null, EditorSelection? Selection = null, SimulationBatch? Simulation = null,
    IReadOnlyDictionary<string, Vector3>? Vectors3 = null, InspectorRequest? Inspector = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool HistoryOnly { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AssetImportRequest? Import { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MenuRequest? Menu { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ComponentCall[]? Following { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public EditorWindowRequest? Window { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public InspectorPreviewRequest? Preview { get; init; }

    [JsonIgnore]
    internal AssetReader? Assets { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AssetDirectory? Directory { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? AssetRevision { get; init; }
}
