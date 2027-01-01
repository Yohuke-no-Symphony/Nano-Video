using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

public sealed record ScriptResult(double? Value, DrawCommand[] Commands, ScriptDiagnostic[] Diagnostics)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int OmittedDrawCommands { get; init; }

    internal ScriptResult ForHistory()
    {
        // The host only requests this for an unconsumed terminal layer. Dynamic materials must
        // still reach the host, even if this frame's other outputs are just ordinary geometry.
        if (!Success || Layers.Count == 0)
        {
            return this;
        }
        var count = 0;
        foreach (var layer in Layers.Values)
        {
            foreach (var command in layer)
            {
                if (command.Material is not null || command.TextStyleId is not null)
                {
                    return this;
                }
            }
            count += layer.Length;
        }
        if (count == 0)
        {
            return this;
        }
        return this with
        {
            Commands = [],
            Layers = Layers.ToDictionary(pair => pair.Key, _ => Array.Empty<DrawCommand>()),
            OmittedDrawCommands = count
        };
    }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public AssetImportResult? Import { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? MenuEnabled { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EditorWindowFrame? Window { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InspectorPreviewFrame? Preview { get; init; }

    public EditorAction[] EditorActions { get; init; } = [];
    public bool Success => !Diagnostics.Any(item => item.IsError);
    public string? Compilation { get; init; }
    public int? WorkerProcessId { get; init; }
    public Dictionary<string, double> Outputs { get; init; } = [];
    public Dictionary<string, Vector2> Vectors { get; init; } = [];
    public Dictionary<string, Vector3> Vectors3 { get; init; } = [];
    public Dictionary<string, DrawCommand[]> Layers { get; init; } = [];
    public Dictionary<string, PropertyValue> ComponentOutputs { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RigParameterWrite[]? AnimatorWrites { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MaterialParameterWrite[]? MaterialWrites { get; init; }
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    internal SimulationSnapshot? Simulation { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public EditorChangeSet? Changes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public InspectorPresentation? Inspector { get; init; }

    internal static ScriptResult Failure(string id, string message) =>
        new(null, [], [new(id, message, 0, 0, true)]);
}
