using NanoVideo.Core.Projects;
using Avalonia.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class PreferencesViewModel : ObservableObject
{
    private readonly ShortcutRow[] commands;
    public PreferencesViewModel(UserSettings settings, IReadOnlyList<WorkbenchCommand> registered)
    {
        PreviewDecodeMode = (int)settings.PreviewDecodeMode;
        Workspace = settings.Workspace;
        LinkAudio = settings.LinkAudio;
        LinkOther = settings.LinkOther;
        AutoSave = settings.AutoSaveMinutes;
        Backup = settings.BackupMinutes;
        Keep = settings.BackupCount;
        ConcurrentTasks = settings.MaximumConcurrentTasks;
        Refresh = settings.AutoRefreshAssets ? 0 : 1;
        Language = Math.Max(0, Array.IndexOf(LanguageIds, settings.Language));
        ScriptMode = settings.OpenScriptsExternally ? 1 : 0;
        EditorPath = settings.ExternalEditor;
        Editor = Editors.FirstOrDefault(item => item.Path == EditorPath) ?? Editors[^1];
        var bindings = ShortcutMap.Resolve(registered, settings.Shortcuts);
        commands = registered.Select(action => new ShortcutRow(action, bindings[action.Id])).ToArray();
        RefreshShortcuts();
    }

    public string[] LanguageIds { get; } = ["system", .. UiLanguage.Packs.Select(pack => pack.LanguageID)];
    public string[] Languages => [UiLanguage.Get("System"), .. UiLanguage.Packs.Select(pack => pack.LanguageName)];
    public string[] RefreshModes => [UiLanguage.Get("Automatic"), UiLanguage.Get("Manual")];
    public string[] ScriptModes => [UiLanguage.Get("BuiltIn"), UiLanguage.Get("External")];
    public EditorChoice[] Editors { get; private set; } = EditorChoice.Discover();
    public bool IsCustom => Editor?.Path is null;
    public ShortcutRow? Selected => SelectedItem?.Row;
    public bool CanEdit => Selected is not null;
    public int PreviewDecodeMode { get; set; }
    public int Language { get; set; }
    public int Refresh { get; set; }
    public int ScriptMode { get; set; }
    public bool LinkAudio { get; set; }
    public bool LinkOther { get; set; }
    public decimal? AutoSave { get; set; }
    public decimal? Backup { get; set; }
    public decimal? Keep { get; set; }
    public decimal? ConcurrentTasks { get; set; }

    [ObservableProperty]
    private string workspace = "";
    [ObservableProperty]
    private string editorPath = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCustom))]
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

    partial void OnFilterChanged(string? value) => RefreshShortcuts();

    private void RefreshShortcuts()
    {
        var selection = Selected;
        var query = Filter?.Trim() ?? "";
        var matches = commands.Where(row => query.Length == 0 ||
            row.Title.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            row.Group.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
            row.Display.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            row.Keycaps.Any(key => key.Contains(query, StringComparison.OrdinalIgnoreCase)));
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
        var (language, refresh, mode, editor) = (Language, Refresh, ScriptMode, Editor?.Path);
        Editors = EditorChoice.Discover();
        OnPropertyChanged(nameof(Languages));
        OnPropertyChanged(nameof(RefreshModes));
        OnPropertyChanged(nameof(ScriptModes));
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
        foreach (var row in commands)
        {
            if (Equals(row.Gesture, row.Command.Default))
            {
                map.Remove(row.Command.Id);
            }
            else
            {
                map[row.Command.Id] = row.Gesture?.ToString() ?? "";
            }
        }
        return current with
        {
            PreviewDecodeMode = (HardwareMode)PreviewDecodeMode,
            Workspace = Path.GetFullPath(Workspace.Trim()),
            LinkAudio = LinkAudio, LinkOther = LinkOther,
            AutoSaveMinutes = ReadNumber(AutoSave), BackupMinutes = ReadNumber(Backup), BackupCount = ReadNumber(Keep),
            MaximumConcurrentTasks = ConcurrentTasks <= StudioTaskService.MAX_CONCURRENCY ? ReadNumber(ConcurrentTasks)
                : throw new InvalidDataException(UiLanguage.Get("Tasks.InvalidLimit")),
            Language = LanguageIds[Language], Shortcuts = map,
            OpenScriptsExternally = ScriptMode == 1, ExternalEditor = path, AutoRefreshAssets = Refresh == 0
        };
    }

    private static int ReadNumber(decimal? number) => number is > 0 and <= int.MaxValue &&
        decimal.Truncate(number.Value) == number.Value ? (int)number.Value :
        throw new InvalidDataException(UiLanguage.Get("InvalidNumber"));
}
