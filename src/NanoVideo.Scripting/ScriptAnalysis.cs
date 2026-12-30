namespace NanoVideo.Scripting;

public sealed record ScriptAnalysis(ScriptPort[] Ports, ScriptDiagnostic[] Diagnostics, bool IsMethodBody)
{
    public bool Success => !Diagnostics.Any(item => item.IsError);
    [System.Text.Json.Serialization.JsonInclude]
    internal ComponentMetadata? Component { get; init; }
    public bool IsComponent => Component is not null;
    public bool IsStateful => Component?.SimulationRate is not null;
    public bool IsEditorTool { get; init; }
}
