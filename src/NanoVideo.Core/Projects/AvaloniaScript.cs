namespace NanoVideo.Core.Projects;

/// <summary>Only implicit editor sources opt in by use. Explicit assembly definitions select their own UI target.</summary>
public static class AvaloniaScript
{
    public static bool IsTool(ScriptAsset script)
    {
        return script.IsEditorOnly && (script.Source.Contains("Avalonia.", StringComparison.Ordinal) ||
            script.Source.Contains("NanoVideo.Desktop", StringComparison.Ordinal) ||
            script.Source.Contains("IDesktopExtension", StringComparison.Ordinal) ||
            script.Path!.EndsWith(".axaml.cs", StringComparison.OrdinalIgnoreCase));
    }
}
