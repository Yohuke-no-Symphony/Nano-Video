namespace VisualMusic.Scripting;

public sealed record ScriptAnalysis(ScriptPort[] Ports, ScriptDiagnostic[] Diagnostics, bool IsMethodBody)
{
    public bool Success => !Diagnostics.Any(item => item.IsError);
}
