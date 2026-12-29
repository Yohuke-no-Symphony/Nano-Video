namespace NanoVideo.Scripting;

internal sealed record ScriptEntry(string Path, string? TypeName, string? MenuPath, ScriptAnalysis? Analysis,
    int PrefixLines, string? ComponentMenu = null, string? EditorMenu = null);
