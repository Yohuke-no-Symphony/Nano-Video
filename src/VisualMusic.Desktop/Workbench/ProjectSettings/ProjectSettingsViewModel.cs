using CommunityToolkit.Mvvm.ComponentModel;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Scripting;

namespace VisualMusic.Desktop.Workbench;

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
    public int Codec { get; set; } = document.Export.Hevc ? 1 : 0;
    public bool PreferHardware { get; set; } = document.Export.PreferHardware;
    public bool CopyCompatibleAudio { get; set; } = document.Export.CopyCompatibleAudio;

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
            Export = new(Codec == 1, PreferHardware, CopyCompatibleAudio)
        };
    }

    private ProjectDocument? Invalid(string key, int page)
    {
        Error = UiLanguage.Get(key);
        Page = page;
        return null;
    }
}
