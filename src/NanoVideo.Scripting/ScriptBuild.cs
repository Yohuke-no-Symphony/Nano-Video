namespace NanoVideo.Scripting;

internal sealed partial record ScriptBuild(string Key, Dictionary<Guid, ScriptEntry> Files, ScriptDiagnostic[] Diagnostics)
{
    public Dictionary<Guid, string> Assemblies { get; init; } = [];
    public EditorWindowSchema[] Windows { get; init; } = [];
    public InspectorRegistration[] Inspectors { get; init; } = [];
}
