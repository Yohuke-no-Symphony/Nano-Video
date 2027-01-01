using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class PreferencesViewModel : ObservableObject
{
    private readonly UserSettings original;
    private readonly ShortcutRow[] commands;
    private readonly IReadOnlyCollection<PreferenceSearchResult> settingsIndex;

    public PreferencesViewModel(UserSettings settings, IReadOnlyList<WorkbenchAction> registered,
        IReadOnlyCollection<PreferenceSearchResult>? settingsIndex = null)
    {
        original = settings;
        this.settingsIndex = settingsIndex ?? [];
        Rendering = new(settings);
        Snap = settings.TimelineSnap;
        EditMode = settings.TimelineEditMode switch { "Ripple" => 1, "Overwrite" => 2, _ => 0 };
        Arguments = settings.ExternalTools.Arguments;
        Extensions = settings.ExternalTools.Extensions;
        IncludeShaders = settings.ExternalTools.IncludeShaders;
        IncludeDefinitions = settings.ExternalTools.IncludeDefinitions;
        IncludeExtra = settings.ExternalTools.IncludeExtra;
        ImageApplication = settings.ExternalTools.Image;
        AudioApplication = settings.ExternalTools.Audio;
        VideoApplication = settings.ExternalTools.Video;
        Workspace = settings.Workspace;
        AutoSave = settings.AutoSaveMinutes;
        Backup = settings.BackupMinutes;
        Keep = settings.BackupCount;
        ConcurrentTasks = settings.MaximumConcurrentTasks;
        ShowFileExtensions = settings.ShowFileExtensions;
        Refresh = settings.AutoRefreshAssets ? 0 : 1;
        Language = Math.Max(0, Array.IndexOf(LanguageIds, settings.Language));
        ScriptMode = settings.OpenScriptsExternally ? 1 : 0;
        EditorPath = settings.ExternalEditor;
        Editor = Editors.FirstOrDefault(item => item.Path == EditorPath) ?? Editors[^1];
        var bindings = ShortcutMap.Resolve(registered, settings.Shortcuts);
        commands = registered.Select(action => new ShortcutRow(action, bindings[action.Id])).ToArray();
        RefreshShortcuts();
    }

    public bool TwoColumns { get; set; }
    public double ThumbnailSize { get; set; } = 64;
    public bool Snap { get; set; }
    public int EditMode { get; set; }
    public string[] EditModes => [UiLanguage.Get("Settings.Normal"), UiLanguage.Get("SequenceRipple"), UiLanguage.Get("SequenceOverwrite")];
    public string Extensions { get; set; } = "";
    public bool IncludeShaders { get; set; }
    public bool IncludeDefinitions { get; set; }
    public bool IncludeExtra { get; set; }
    public string ImageApplication { get; set; }
    public string VideoApplication { get; set; }
    public string AudioApplication { get; set; }
    public string? Solution { get; init; }
    public bool HasProject => Solution is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewCommand))]
    private string arguments = "";

    public string PreviewCommand
    {
        get
        {
            var solution = Solution ?? Path.Combine(Workspace, "Project.sln");
            var source = Path.Combine(Path.GetDirectoryName(solution) ?? "", "Assets", "Example.cs");
            try
            {
                var info = ExternalEditorLauncher.Build(Editor?.Path ?? EditorPath, solution, source, 12, 4, Arguments);
                return string.Join(" ", new[] { info.FileName }.Concat(info.ArgumentList)
                    .Select(value => value.Contains(' ') ? $"\"{value}\"" : value));
            }
            catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException)
            {
                return error.Message;
            }
        }
    }

    internal ExternalToolsSettings Tools()
    {
        _ = ExternalEditorLauncher.Expand(Arguments, "Project.sln", null, 1, 1);
        return new()
        {
            Arguments = Arguments.Trim(),
            Extensions = Extensions.Trim(),
            IncludeShaders = IncludeShaders,
            IncludeDefinitions = IncludeDefinitions,
            IncludeExtra = IncludeExtra,
            Image = ImageApplication.Trim(),
            Video = VideoApplication.Trim(),
            Audio = AudioApplication.Trim()
        };
    }

    public string[] LanguageIds { get; } = ["system", .. UiLanguage.Packs.Select(pack => pack.LanguageID)];
    public string[] Languages => [UiLanguage.Get("System"), .. UiLanguage.Packs.Select(pack => pack.LanguageName)];
    public string[] RefreshModes => [UiLanguage.Get("Automatic"), UiLanguage.Get("Manual")];
    public string[] ScriptModes => [UiLanguage.Get("BuiltIn"), UiLanguage.Get("External")];
    public EditorChoice[] Editors { get; private set; } = EditorChoice.Discover();
    public bool IsCustom => Editor?.Path is null;
    public ShortcutRow? Selected => SelectedItem?.Row;
    public bool CanEdit => Selected is not null;
    public RenderPreferencesViewModel Rendering { get; }
    public int Language { get; set; }
    public int Refresh { get; set; }
    public bool ShowFileExtensions { get; set; }
    public int ScriptMode { get; set; }
    public decimal? AutoSave { get; set; }
    public decimal? Backup { get; set; }
    public decimal? Keep { get; set; }
    public decimal? ConcurrentTasks { get; set; }

    [ObservableProperty]
    private string workspace = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PreviewCommand))]
    private string editorPath = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
    [NotifyPropertyChangedFor(nameof(PreviewCommand))]
    private EditorChoice? editor;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Selected))]
    [NotifyPropertyChangedFor(nameof(CanEdit))]
    private ShortcutListItem? selectedItem;
    [ObservableProperty]
    private ShortcutListItem[] visible = [];
    [ObservableProperty]
    private string? filter;
    [ObservableProperty]
    private bool recording;
    [ObservableProperty]
    private string error = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Searching))]
    [NotifyPropertyChangedFor(nameof(NoResults))]
    private string? search;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NoResults))]
    private PreferenceSearchResult[] results = [];

    [ObservableProperty]
    private string searchHint = "";

    public bool Searching => !string.IsNullOrWhiteSpace(Search);
    public bool NoResults => Searching && Results.Length == 0;

    partial void OnSearchChanged(string? value) => RefreshResults();

    private void RefreshResults()
    {
        var query = Search?.Trim() ?? "";
        if (query.Length == 0)
        {
            Results = [];
            return;
        }

        var settings = settingsIndex.Where(item => item.Matches(query))
            .OrderByDescending(item => item.Title.Equals(query, StringComparison.CurrentCultureIgnoreCase))
            .ThenByDescending(item => item.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase));
        var allCommands = UiLanguage.Get("Shortcuts").Contains(query, StringComparison.CurrentCultureIgnoreCase);
        var shortcuts = commands.Where(row => allCommands || row.Matches(query))
            .Select(row => new PreferenceSearchResult("Shortcuts", row.Command.Id, Command: row));
        Results = [.. settings, .. shortcuts];
    }

    public ShortcutListItem SelectCommand(ShortcutRow command)
    {
        var item = Visible.FirstOrDefault(entry => entry.Row == command);
        if (item is null)
        {
            Filter = "";
            item = Visible.First(entry => entry.Row == command);
        }
        SelectedItem = item;
        return item;
    }

    partial void OnFilterChanged(string? value) => RefreshShortcuts();

    private void RefreshShortcuts()
    {
        var selection = Selected;
        var query = Filter?.Trim() ?? "";
        var matches = commands.Where(row => row.Matches(query));
        var items = new List<ShortcutListItem>();
        foreach (var group in matches.GroupBy(row => row.Command.Group))
        {
            items.Add(new(UiLanguage.Get(group.Key)));
            items.AddRange(group.Select(row => new ShortcutListItem("", row)));
        }
        Visible = [.. items];
        SelectedItem = Visible.FirstOrDefault(item => item.IsCommand && item.Row == selection)
            ?? Visible.FirstOrDefault(item => item.IsCommand);
    }

    partial void OnSelectedItemChanged(ShortcutListItem? value)
    {
        Recording = false;
        Error = "";
    }

    public void RefreshLabels()
    {
        Rendering.RefreshLabels();
        var (language, refresh, mode, editor) = (Language, Refresh, ScriptMode, Editor?.Path);
        Editors = EditorChoice.Discover();
        OnPropertyChanged(nameof(Languages));
        OnPropertyChanged(nameof(RefreshModes));
        OnPropertyChanged(nameof(ScriptModes));
        var editMode = EditMode;
        OnPropertyChanged(nameof(EditModes));
        EditMode = editMode;
        OnPropertyChanged(nameof(EditMode));
        OnPropertyChanged(nameof(Editors));
        Language = language;
        Refresh = refresh;
        ScriptMode = mode;
        Editor = Editors.FirstOrDefault(choice => choice.Path == editor) ?? Editors[^1];
        OnPropertyChanged(nameof(Language));
        OnPropertyChanged(nameof(Refresh));
        OnPropertyChanged(nameof(ScriptMode));
        OnPropertyChanged(nameof(Editor));
        foreach (var row in commands)
        {
            row.RefreshLabels();
        }
        RefreshShortcuts();
        RefreshResults();
    }

    public void Record(KeyGesture? gesture)
    {
        Recording = false;
        if (Selected is null)
        {
            return;
        }
        var duplicate = gesture is null ? null :
            commands.FirstOrDefault(row => row != Selected && Equals(gesture, row.Gesture));
        if (duplicate is not null)
        {
            Error = UiLanguage.Format("Conflict", duplicate.Title);
            return;
        }
        Error = "";
        Selected.Gesture = gesture;
        RefreshResults();
        if (!string.IsNullOrWhiteSpace(Filter))
        {
            RefreshShortcuts();
        }
    }

    public void Restore()
    {
        Recording = false;
        foreach (var row in commands)
        {
            row.Gesture = row.Command.Default;
        }
        RefreshShortcuts();
        RefreshResults();
        Error = "";
    }

    public UserSettings Build(UserSettings current)
    {
        if (string.IsNullOrWhiteSpace(Workspace))
        {
            throw new InvalidDataException(UiLanguage.Get("MissingWorkspace"));
        }
        var path = (Editor?.Path ?? EditorPath)?.Trim() ?? "";
        if ((IsCustom || path.Length > 0 && path != "auto") && (!Path.IsPathFullyQualified(path)
            || !(File.Exists(path) || OperatingSystem.IsMacOS() && ExternalEditorLauncher.IsBundle(path))))
        {
            throw new InvalidDataException(UiLanguage.Get("MissingIde"));
        }
        var map = new Dictionary<string, string>(current.Shortcuts ?? []);
        var initialBindings = ShortcutMap.Resolve(commands.Select(row => row.Command).ToArray(), original.Shortcuts);
        foreach (var row in commands)
        {
            if (Equals(row.Gesture, initialBindings[row.Command.Id]))
            {
                continue;
            }
            if (Equals(row.Gesture, row.Command.Default))
            {
                map.Remove(row.Command.Id);
            }
            else
            {
                map[row.Command.Id] = row.Gesture?.ToString() ?? "";
            }
        }
        var tools = Tools();
        foreach (var application in new[] { tools.Image, tools.Video, tools.Audio })
        {
            if (application.Length > 0 && (!Path.IsPathFullyQualified(application) ||
                !File.Exists(application) && !(OperatingSystem.IsMacOS() && ExternalEditorLauncher.IsBundle(application))))
            {
                throw new InvalidDataException(UiLanguage.Format("Settings.MissingApp", application));
            }
        }
        var editingMode = EditMode switch { 1 => "Ripple", 2 => "Overwrite", _ => "Normal" };
        var folder = Path.GetFullPath(Workspace.Trim());
        var autoSave = ReadNumber(AutoSave);
        var backup = ReadNumber(Backup);
        var keep = ReadNumber(Keep);
        return Rendering.Build(current) with
        {
            ExternalTools = tools == original.ExternalTools ? current.ExternalTools : tools,
            TimelineEditMode = editingMode == original.TimelineEditMode ? current.TimelineEditMode : editingMode,
            TimelineSnap = Snap == original.TimelineSnap ? current.TimelineSnap : Snap,
            Workspace = folder == original.Workspace ? current.Workspace : folder,
            AutoSaveMinutes = autoSave == original.AutoSaveMinutes ? current.AutoSaveMinutes : autoSave,
            BackupMinutes = backup == original.BackupMinutes ? current.BackupMinutes : backup,
            BackupCount = keep == original.BackupCount ? current.BackupCount : keep,
            MaximumConcurrentTasks = ConcurrentTasks == original.MaximumConcurrentTasks ? current.MaximumConcurrentTasks :
                ConcurrentTasks <= StudioTaskService.MAX_CONCURRENCY ? ReadNumber(ConcurrentTasks)
                : throw new InvalidDataException(UiLanguage.Get("Tasks.InvalidLimit")),
            Language = LanguageIds[Language] == original.Language ? current.Language : LanguageIds[Language],
            Shortcuts = map,
            ShowFileExtensions = ShowFileExtensions == original.ShowFileExtensions ? current.ShowFileExtensions : ShowFileExtensions,
            OpenScriptsExternally = (ScriptMode == 1) == original.OpenScriptsExternally ? current.OpenScriptsExternally : ScriptMode == 1,
            ExternalEditor = path == original.ExternalEditor ? current.ExternalEditor : path,
            AutoRefreshAssets = (Refresh == 0) == original.AutoRefreshAssets ? current.AutoRefreshAssets : Refresh == 0
        };
    }

    private static int ReadNumber(decimal? number) => number is > 0 and <= int.MaxValue &&
        decimal.Truncate(number.Value) == number.Value ? (int)number.Value :
        throw new InvalidDataException(UiLanguage.Get("InvalidNumber"));
}
