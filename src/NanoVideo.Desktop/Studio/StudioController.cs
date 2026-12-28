using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ViewModels;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly StudioHost host;
    private readonly MainWindowViewModel model;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(10) };
    private ProjectHistory history = new();
    private ProjectDocument? saved;
    private ProjectDocument? backedUp;
    private DateTime saveTime;
    private DateTime backupTime;
    private bool closing;
    private bool confirmed;

    public StudioController(MainWindow window, StudioHost host)
    {
        Window = window;
        this.host = host;
        model = (MainWindowViewModel)window.DataContext!;
        Menu("File", "Welcome", WelcomeAsync);
        Menu("File", "New", () => CreateAsync(false), Key.N);
        Menu("File", "Open", () => OpenPickerAsync(false), Key.O);
        Menu("File", "OpenWindow", () => OpenPickerAsync(true));
        Menu("File", "Save", SaveAsync, Key.S);
        Menu("File", "SaveAs", () => CreateAsync(true), Key.S, true);
        Menu("File", "Restore", RecoverAsync);
        Menu("Edit", "Undo", () => RestoreHistory(true), Key.Z);
        Menu("Edit", "Redo", () => RestoreHistory(false), Key.Z, true);
        Menu("Edit", "ProjectSettings", ProjectSettingsAsync);
        Menu("Edit", "Settings", SettingsAsync);
        Menu("Assets", "Import", ImportAsync, Key.I);
        Menu("Assets", "Refresh", RefreshAssetsAsync);
        Menu("Assets", "Collect", CollectAsync);
        Window.SetPanel(WorkbenchPanel.Assets, CreateAssets());
        InitializeGraph();
        InitializeCode();
        InitializeScriptProjects();
        InitializeLibrary();
        InitializePlayback();
        InitializeTimelineAssets();
        ApplySettings();
        host.SettingsChanged += ApplySettings;
        Window.Closed += (_, _) => host.SettingsChanged -= ApplySettings;
        Window.Closing += OnClosing;
        Window.Closed += (_, _) => timer.Stop();
        timer.Tick += (_, _) => _ = RunAsync(AutoSaveAsync);
        timer.Start();
    }

    public MainWindow Window { get; }
    public ProjectFile? File { get; private set; }
    public ProjectDocument Document => model.Project;
    public event Action? Changed;
    public event Action? Opened;
    private event Action? Persisted;

    private HardwareMode previewDecodeMode;

    private void ApplySettings()
    {
        Window.SetShortcuts(host.Settings.Shortcuts);
        if (previewDecodeMode != host.Settings.PreviewDecodeMode)
        {
            previewDecodeMode = host.Settings.PreviewDecodeMode;
            if (File is not null)
            {
                _ = ReloadAsync();
            }
        }
    }

    private void Menu(string menu, string title, Func<Task> action, Key? key = null, bool shift = false)
    {
        var modifiers = ShortcutMap.PrimaryModifier;
        if (shift)
        {
            modifiers |= KeyModifiers.Shift;
        }
        Window.AddMenuCommand(menu, title, new AsyncRelayCommand(() => RunAsync(action)),
            key.HasValue ? new KeyGesture(key.Value, modifiers) : null);
    }

    internal async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (Window.IsVisible)
            {
                await Choose(Window, UiLanguage.Get("ActionFailed"), error.Message, UiLanguage.Get("Ok"));
            }
        }
    }

    public void Attach(ProjectFile file)
    {
        file = TimelineFiles.Prepare(file);
        file = file with { Document = ScriptAssets.Normalize(file.Document) };
        history = new();
        saved = backedUp = file.Document;
        saveTime = backupTime = DateTime.UtcNow;
        File = file;
        model.Project = file.Document;
        model.Modified = false;
        Opened?.Invoke();
        Changed?.Invoke();
    }

    public void Edit(ProjectDocument document)
    {
        document = ClipLinks.Propagate(Document, document);
        document = AssetFolders.Prune(document);
        if (document == Document)
        {
            return;
        }
        document = SaveNewScripts(document);
        history.Record(Document);
        Apply(document);
    }

    private void Apply(ProjectDocument document)
    {
        model.Project = document;
        model.Modified = saved != document;
        if (File is not null)
        {
            File = File with { Document = document };
        }
        Changed?.Invoke();
    }

    private async Task RestoreHistory(bool undo)
    {
        await FlushScriptAsync();
        var current = Document;
        var target = undo ? history.Undo(current) : history.Redo(current);
        if (current == target)
        {
            return;
        }
        var original = target;
        try
        {
            if (File is { } file && current.TimelineId == target.TimelineId &&
                target.Scripts.Any(s => current.Scripts.Any(now =>
                    now.Id == s.Id && now.Path == s.Path && now.Source != s.Source)))
            {
                target = ScriptFiles.ForRestore(current, target);
                target = ScriptFiles.Save(file with { Document = target }).Document;
            }
        }
        catch
        {
            // 磁盘同步失败时恢复两个历史栈，以便解决冲突后继续撤销或重做。
            _ = undo ? history.Redo(original) : history.Undo(original);
            throw;
        }
        Apply(target);
    }

    private Task SaveAsync() => SaveAsync(null);

    private async Task SaveAsync(TimelineTemplate? template)
    {
        await FlushScriptAsync();
        if (File is null)
        {
            if (template is null)
            {
                await CreateAsync(true);
            }
            return;
        }
        if (pendingDocuments)
        {
            throw new IOException(UiLanguage.Get("ExternalChangesPending"));
        }
        try
        {
            if (template is null)
            {
                File = ProjectStore.Persist(File);
                model.Project = File.Document;
                Persisted?.Invoke();
            }
            else
            {
                var folder = assets.Model.InTimelines ? assets.Model.CurrentFolder : AssetFolders.TimelineRoot;
                var created = template.CreateTimeline(File, AssetFolders.RelativePath(Document, folder));
                ActivateTimeline(created.Document);
            }
        }
        catch (IOException) when (TimelineFiles.HasExternalChanges(File))
        {
            pendingDocuments = pendingRefresh = true;
            throw;
        }
        saved = Document;
        model.Modified = false;
        saveTime = DateTime.UtcNow;
        MaintainScriptProject(force: true);
        RememberAssetState();
    }

    private async Task AutoSaveAsync()
    {
        if (File is null)
        {
            return;
        }
        var now = DateTime.UtcNow;
        if (backedUp != Document && (now - backupTime).TotalMinutes >= host.Settings.BackupMinutes)
        {
            backupTime = now;
            ProjectStore.Backup(File, host.Settings.BackupCount);
            backedUp = Document;
        }
        if (!pendingRefresh && !(pendingScripts && host.Settings.AutoRefreshAssets) &&
            model.Modified && (now - saveTime).TotalMinutes >= host.Settings.AutoSaveMinutes)
        {
            saveTime = now;
            await SaveAsync();
        }
    }

    private async Task RecoverAsync()
    {
        if (File is null)
        {
            return;
        }
        var chosen = await Window.StorageProvider.OpenFilePickerAsync(new()
        {
            Title = UiLanguage.Get("ChooseBackup"),
            SuggestedStartLocation = await Window.StorageProvider.TryGetFolderFromPathAsync(
                new Uri(Path.Combine(File.DirectoryPath, "backup"))),
            FileTypeFilter = [new(UiLanguage.Get("BackupTitle")) { Patterns = ["*.nvproj"] }]
        });
        if (chosen.FirstOrDefault()?.Path.LocalPath is { } path)
        {
            Edit(ProjectStore.Restore(File, path).Document);
        }
    }

    internal async Task<bool> CanReplaceAsync()
    {
        if (!await CanDiscardCode())
        {
            return false;
        }
        if (!model.Modified)
        {
            return true;
        }
        var choice = await Choose(Window, UiLanguage.Get("Unsaved"), UiLanguage.Format("SaveChanges", Document.Name),
            UiLanguage.Get("Save"), UiLanguage.Get("Discard"), UiLanguage.Get("Cancel"));
        if (choice == 1)
        {
            await SaveAsync();
            return !model.Modified;
        }
        return choice == 2;
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs args)
    {
        if (confirmed || !model.Modified && !code.HasUnappliedChanges)
        {
            return;
        }
        args.Cancel = true;
        if (closing)
        {
            return;
        }
        closing = true;
        await RunAsync(async () =>
        {
            if (await CanReplaceAsync())
            {
                confirmed = true;
                Window.Close();
            }
        });
        closing = false;
    }
}
