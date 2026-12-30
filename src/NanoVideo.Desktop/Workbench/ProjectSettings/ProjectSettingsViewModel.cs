using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ProjectSettingsViewModel(ProjectDocument document) : ObservableObject
{
    public string Name { get; set; } = document.Name;
    public string ScriptNamespace { get; set; } = document.ScriptNamespace;

    [ObservableProperty]
    private string error = "";

    internal ProjectDocument? Build(ProjectDocument current)
    {
        var name = Name?.Trim() ?? "";
        var scriptNamespace = ScriptNamespace?.Trim() ?? "";
        try
        {
            _ = ProjectCreationService.Target(".", name);
        }
        catch (ArgumentException)
        {
            Error = UiLanguage.Get("InvalidProjectName");
            return null;
        }
        if (!ScriptLanguage.IsValidNamespace(scriptNamespace))
        {
            Error = UiLanguage.Get("InvalidNamespace");
            return null;
        }
        Error = "";
        return current with { Name = name, ScriptNamespace = scriptNamespace };
    }
}
