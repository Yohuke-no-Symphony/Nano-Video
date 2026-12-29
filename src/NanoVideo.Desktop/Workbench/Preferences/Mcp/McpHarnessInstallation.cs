namespace NanoVideo.Desktop.Workbench;

internal sealed record McpHarnessInstallation(McpHarnessKind Kind, string Id, string Name, string ConfigPath,
    string SkillDirectory, bool Installed)
{
    internal McpHarnessSkillState SkillState { get; init; }
}
