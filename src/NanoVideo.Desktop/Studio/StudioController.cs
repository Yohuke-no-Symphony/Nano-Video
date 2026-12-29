using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.ViewModels;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly StudioHost host;
    private readonly TaskCenterViewModel taskCenter;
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
        Operations = new(host.Tasks, () => File?.Document.Name, () => File?.Path);
        taskCenter = new(host.Tasks, Operations.Id);
        taskCenter.EditingRestrictionChanged += RestrictEditing;
        window.TaskCenter.DataContext = taskCenter;
        window.Closed += (_, _) =>
        {
            taskCenter.Dispose();
            Operations.Close();
        };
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
        InitializeStyles();
        InitializeConsole();
        Window.AddMenuCommand("Help", "About", new RelayCommand(() => AboutWindow.Open(Window)));
        ApplySettings();
        host.SettingsChanged += ApplySettings;
        Window.Closed += (_, _) => host.SettingsChanged -= ApplySettings;
        Window.Closing += OnClosing;
        Window.Closed += (_, _) => timer.Stop();
        timer.Tick += (_, _) => _ = RunAsync(AutoSaveAsync);
        timer.Start();
    }

    public MainWindow Window { get; }
    internal StudioTaskScope Operations { get; }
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
        Window.AddMenuCommand(menu, title, new AsyncRelayCommand(() => RunAsync(action), () => !Operations.IsEditingRestricted),
            key.HasValue ? new KeyGesture(key.Value, modifiers) : null);
    }

    private void RestrictEditing(bool restricted)
    {
        // Tools retain their body when detached into floating windows.
        foreach (var tool in Window.Workbench.Tools)
        {
            tool.Body.IsEnabled = !restricted;
        }
        foreach (var action in Window.Commands)
        {
            if (action.Command is IRelayCommand command)
            {
                command.NotifyCanExecuteChanged();
            }
        }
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

    public void Attach(ProjectFile file, ScriptVersion? compiled = null)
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
        currentVersion = compiled;
        Changed?.Invoke();
        _ = ReloadAsync();
    }

    public void Edit(ProjectDocument document)
    {
        document = ClipLinks.Propagate(Document, document);
        document = AssetFolders.Prune(document);
        if (document == Document)
        {
            return;
        }
        if (File is not null && document.Scripts != Document.Scripts)
        {
            foreach (var script in document.Scripts.Where(s => s.Path is null && Document.Scripts.All(old => old.Id != s.Id)))
            {
                generatedAssets.Add(script.Id);
            }
        }
        document = SaveNewScripts(document);
        history.Record(Document);
        Apply(document, reusePreview: true);
    }

    private void Apply(ProjectDocument document, bool reusePreview = false)
    {
        model.Project = document;
        model.Modified = saved != document;
        if (File is not null)
        {
            File = File with { Document = document };
        }
        Changed?.Invoke();
        if (!reusePreview || !TryRefreshFrame(Document))
        {
            _ = ReloadAsync();
        }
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
            var restoredPaths = File is { } project && AssetOperations.Restore(project, target, generatedAssets, undo);
            if (restoredPaths)
            {
                RememberAssetState();
            }
            else if (File is { } file && current.TimelineId == target.TimelineId &&
                target.Scripts.Any(s => current.Scripts.Any(now =>
                    now.Id == s.Id && now.Path == s.Path && now.Source != s.Source)))
            {
                target = ScriptFiles.ForRestore(current, target);
                target = ScriptFiles.Save(file with { Document = target }).Document;
            }
            if (!restoredPaths && File is { } opened && target.Resources.Any(resource => resource.IsText &&
                current.Resources.Any(now => now.Id == resource.Id && now.Path == resource.Path && now.Source != resource.Source)))
            {
                var restored = target.Resources.Select(resource =>
                    current.Resources.FirstOrDefault(now => now.Id == resource.Id && now.Path == resource.Path) is { } existing
                        ? resource with { Revision = existing.Revision } : resource).ToArray();
                target = AssetDatabase.SaveResources(opened with { Document = target with { Resources = restored } }).Document;
                RememberAssetState();
            }
        }
        catch
        {
            // 磁盘同步失败时恢复两个历史栈，以便解决冲突后继续撤销或重做。
            _ = undo ? history.Redo(original) : history.Undo(original);
            throw;
        }
        Apply(target, reusePreview: true);
    }

    private Task SaveAsync() => SaveAsync(null);

    private async Task SaveAsync(TimelineTemplate? template, bool automatic = false)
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
        var name = template is null ? "Tasks.SaveProject" : "Tasks.CreateTimeline";
        await Operations.RunAsync(name, async context =>
        {
            var file = File;
            var folder = assets.Model.CurrentFolder;
            ProjectFile result;
            try
            {
                result = await Task.Run(() => template is null ? ProjectStore.Persist(file)
                    : template.CreateTimeline(file, AssetFolders.RelativePath(file.Document, folder)));
            }
            catch (IOException) when (TimelineFiles.HasExternalChanges(file))
            {
                pendingDocuments = pendingRefresh = true;
                throw;
            }
            if (File != file)
            {
                return;
            }
            File = result;
            if (template is null)
            {
                model.Project = result.Document;
                Persisted?.Invoke();
            }
            else
            {
                ActivateTimeline(result.Document);
            }
            saved = Document;
            model.Modified = false;
            saveTime = DateTime.UtcNow;
            context.ReportProgress(new("Tasks.SyncScripts"));
            await SyncScriptProjectAsync(File);
            RememberAssetState();
        }, keepHistory: !automatic);
    }

    private async Task AutoSaveAsync()
    {
        if (File is null || closing || Operations.IsEditingRestricted)
        {
            return;
        }
        var now = DateTime.UtcNow;
        if (backedUp != Document && (now - backupTime).TotalMinutes >= host.Settings.BackupMinutes)
        {
            backupTime = now;
            var file = File;
            var keep = host.Settings.BackupCount;
            await Operations.RunAsync("Tasks.BackupProject", _ => Task.Run(() => ProjectStore.Backup(file, keep)),
                keepHistory: false);
            if (File != file)
            {
                return;
            }
            backedUp = file.Document;
        }
        if (!pendingRefresh && !(pendingScripts && host.Settings.AutoRefreshAssets) &&
            model.Modified && (now - saveTime).TotalMinutes >= host.Settings.AutoSaveMinutes)
        {
            saveTime = now;
            await SaveAsync(null, automatic: true);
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
            await Operations.RunAsync("Tasks.RestoreProject", async context =>
            {
                var file = File;
                var restored = await Task.Run(() => ProjectStore.Restore(file, path), context.CancellationToken);
                context.EnterCommit();
                if (file == File)
                {
                    Edit(restored.Document);
                }
            }, canCancel: true);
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
        if (confirmed || !model.Modified && !code.HasUnappliedChanges && !HasPendingWork())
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
            if (Operations.IsEditingRestricted)
            {
                await host.Tasks.FinishEditsAsync(Operations.Id);
            }
            if (await CanReplaceAsync())
            {
                Window.IsEnabled = false;
                SequenceEditor.AudioView?.Clear();
                Operations.Close();
                await Operations.DrainAsync();
                confirmed = true;
                Window.Close();
            }
        });
        closing = false;
    }

    private bool HasPendingWork() => host.Tasks.GetSnapshots().Any(task =>
        task.ScopeId == Operations.Id && !task.IsFinished && task.Id != loading?.Id);
}
