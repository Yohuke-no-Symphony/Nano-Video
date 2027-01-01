using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Scripting;
using NanoVideo.Desktop.Assets;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ProjectSettingsViewModel(ProjectDocument document) : ObservableObject
{
    public string Name { get; set; } = document.Name;
    public string ScriptNamespace { get; set; } = document.ScriptNamespace;

    public decimal? ImageSeconds { get; set; } = (decimal)document.Defaults.ImageSeconds;
    public decimal? TransitionSeconds { get; set; } = (decimal)document.Defaults.TransitionSeconds;
    public Dictionary<AssetKind, MediaSettingsDraft> Imports { get; } = new()
    {
        [AssetKind.Image] = new(document.Defaults.Image),
        [AssetKind.Video] = new(document.Defaults.Video),
        [AssetKind.Audio] = new(document.Defaults.Audio)
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Searching))]
    [NotifyPropertyChangedFor(nameof(NoResults))]
    private string? search;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoResults))]
    private PreferenceSearchResult[] results = [];
    public bool Searching => !string.IsNullOrWhiteSpace(Search);
    public bool NoResults => Searching && Results.Length == 0;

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
        if (ImageSeconds is not > 0 || TransitionSeconds is not > 0)
        {
            Error = UiLanguage.Get("InvalidNumber");
            return null;
        }
        if (Imports.Values.Any(value => !value.Valid))
        {
            Error = UiLanguage.Get("MediaImportSettingsInvalid");
            return null;
        }
        var defaults = current.Defaults;
        MediaImportSettings? Updated(AssetKind kind) => Imports[kind].Modified
            ? Imports[kind].Build(defaults.For(kind) ?? new()) : defaults.For(kind);
        Error = "";
        return current with
        {
            Name = name,
            ScriptNamespace = scriptNamespace,
            Defaults = defaults with
            {
                ImageSeconds = (double)ImageSeconds.Value,
                TransitionSeconds = (double)TransitionSeconds.Value,
                Image = Updated(AssetKind.Image),
                Video = Updated(AssetKind.Video),
                Audio = Updated(AssetKind.Audio)
            }
        };
    }
}
