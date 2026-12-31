namespace NanoVideo.Scripting;

internal sealed record ScriptBuild(string Key, Dictionary<Guid, ScriptEntry> Files, ScriptDiagnostic[] Diagnostics)
{
    public EditorWindowSchema[] Windows { get; init; } = [];
    public InspectorRegistration[] Inspectors { get; init; } = [];
}
