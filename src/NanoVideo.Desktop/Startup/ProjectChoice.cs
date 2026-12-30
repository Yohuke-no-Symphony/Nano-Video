using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Library;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Startup;

internal sealed class ProjectChoice(string name, string icon, LibraryEntry? template = null, bool blank = false,
    bool example = false) : ObservableObject
{
    public string Icon { get; } = icon;
    public LibraryEntry? Template { get; } = template;
    public string Category => Template?.TemplateCategory ?? "";
    public bool Blank { get; } = blank;
    public bool Example { get; } = example;
    public string Name => Blank ? UiLanguage.Get("BlankProject") : Template?.Name ?? name;
    public string Origin => UiLanguage.Get(Example ? "NightExample" : Template is null
        ? "BasicTemplate" : Template.BuiltIn ? "LibraryBuiltIn" : "LibraryPersonal");

    public override string ToString() => Name;

    public void RefreshLabels()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Origin));
    }
}
