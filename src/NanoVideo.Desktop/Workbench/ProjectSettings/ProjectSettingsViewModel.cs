using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ProjectSettingsViewModel(ProjectDocument document) : ObservableObject
{
    public string Name { get; set; } = document.Name;
    public string ScriptNamespace { get; set; } = document.ScriptNamespace;
    public string TimelineName => document.TimelineName;
    public string Width { get; set; } = document.Width.ToString();
    public string Height { get; set; } = document.Height.ToString();
    public string Rate { get; set; } = document.FrameRate.Denominator == 1
        ? document.FrameRate.Numerator.ToString()
        : $"{document.FrameRate.Numerator}/{document.FrameRate.Denominator}";
    public ExportOptionsViewModel Export { get; } = new(document.Export);

    [ObservableProperty]
    private string error = "";

    [ObservableProperty]
    private int page;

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
            return Invalid("InvalidProjectName", 0);
        }
        if (!ScriptLanguage.IsValidNamespace(scriptNamespace))
        {
            return Invalid("InvalidNamespace", 0);
        }
        var parts = Rate?.Split('/') ?? [];
        var denominator = 1;
        if (!int.TryParse(Width, out var width) || width <= 0 || width % 2 != 0 ||
            !int.TryParse(Height, out var height) || height <= 0 || height % 2 != 0 ||
            parts.Length is < 1 or > 2 || !int.TryParse(parts[0], out var numerator) || numerator <= 0 ||
            parts.Length == 2 && (!int.TryParse(parts[1], out denominator) || denominator <= 0))
        {
            return Invalid("InvalidCanvasRate", 1);
        }
        if (current.TimelineId != document.TimelineId)
        {
            return Invalid("MissingTimeline", 1);
        }
        Error = "";
        return current with
        {
            Name = name, ScriptNamespace = scriptNamespace,
            Width = width, Height = height, FrameRate = new(numerator, denominator),
            Export = Export.Build()
        };
    }

    private ProjectDocument? Invalid(string key, int page)
    {
        Error = UiLanguage.Get(key);
        Page = page;
        return null;
    }
}
