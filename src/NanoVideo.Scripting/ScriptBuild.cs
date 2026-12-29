namespace NanoVideo.Scripting;

internal sealed record ScriptBuild(string Key, Dictionary<Guid, ScriptEntry> Files, ScriptDiagnostic[] Diagnostics);
