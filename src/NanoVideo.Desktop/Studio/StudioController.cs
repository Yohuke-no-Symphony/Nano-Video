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
using NanoVideo.Pipeline;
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

    public StudioController(MainWindow window, StudioHost host, StudioTaskScope? scope = null)
    {
        Window = window;
        this.host = host;
        assets = new(host.WindowState);
        Operations = scope ?? new(host.Tasks, () => File?.Document.Name, () => File?.Path);
        taskCenter = new(host.Tasks, Operations.Id);
        taskCenter.EditingRestrictionChanged += RestrictEditing;
        window.TaskCenter.DataContext = taskCenter;
        window.AssetProgress.DataContext = taskCenter;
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
        Menu("File", "CloseProject", () => RequestCloseAsync());
        Menu("File", "Save", SaveAsync, Key.S);
        Menu("File", "SaveAs", () => CreateAsync(true), Key.S, true);
        Menu("File", "Restore", RecoverAsync);
        Menu("File", "VersionManage", () => ManageOutputAsync(Document.TimelineId));
        Menu("File", "AssetPackageImport", () => ImportAssetPackageAsync());
        Menu("File", "AssetPackageExport", () => ExportAssetPackageAsync());
        InitializeHistory();
        Menu("Edit", "ProjectSettings", ProjectSettingsAsync);
        Menu("Edit", "Settings", SettingsAsync);
        Menu("Assets", "Import", ImportAsync, Key.I);
        Menu("Assets", "Refresh", RefreshAssetsAsync);
        Window.SetPanel(WorkbenchPanel.Assets, CreateAssets());
        InitializeGraph();
        InitializeCode();
        InitializeScriptProjects();
        InitializeLibrary();
        InitializePlayback();
        InitializeSource();
        InitializeTimelineAssets();
        InitializeStyles();
        InitializeConsole();
        InitializeEditorWindows();
        InitializeRigs();
        InitializeExtensions();
        InitializeImports();
        Window.AddMenuCommand("Help", "About", new RelayCommand(() => AboutWindow.Open(Window)));
        ApplySettings();
        host.SettingsChanged += ApplySettings;
        Window.Closed += (_, _) => host.SettingsChanged -= ApplySettings;
        Window.Closing += OnClosing;
        Window.Closed += (_, _) => timer.Stop();
        timer.Tick += (_, _) => _ = RunAsync(AutoSaveAsync);
        timer.Start();
        host.Register(this);
    }

    public MainWindow Window { get; }
    internal StudioTaskScope Operations { get; }
    public ProjectFile? File { get; private set; }
    public ProjectDocument Document => model.Project;
    public event Action? Changed;
    public event Action? Opened;
    private event Action? Persisted;

    private HardwareMode previewDecodeMode;
    private string? editingMode;
    private bool? snapDefault;
    private ExternalToolsSettings? ideSettings;

    private void ApplySettings()
    {
        if (editingMode != host.Settings.TimelineEditMode)
        {
            editingMode = host.Settings.TimelineEditMode;
            SequenceEditor.Ripple = editingMode == "Ripple";
            SequenceEditor.Overwrite = editingMode == "Overwrite";
        }
        if (snapDefault != host.Settings.TimelineSnap)
        {
            snapDefault = host.Settings.TimelineSnap;
            SequenceEditor.Snap = host.Settings.TimelineSnap;
        }
        if (ideSettings != host.Settings.ExternalTools)
        {
            ideSettings = host.Settings.ExternalTools;
            projectNamespace = null;
            MaintainScriptProject();
        }
        preview.GpuCacheMiB = host.Settings.PreviewGpuCacheMiB;
        transport.Quality = PreviewQualitySettings.Parse(host.Settings.PreviewQuality);
        transport.PreviewFrameRate = host.Settings.PreviewFrameRate;
        Window.SetShortcuts(host.Settings.Shortcuts);
        UpdateHistoryLabels();
        assets.Model.OpenScriptsExternally = host.Settings.OpenScriptsExternally;
        if (assets.Model.ShowFileExtensions != host.Settings.ShowFileExtensions)
        {
            assets.Model.ShowFileExtensions = host.Settings.ShowFileExtensions;
            RefreshRigFileNames();
            RefreshAssetTitles();
        }
        if (previewDecodeMode != host.Settings.PreviewDecodeMode)
        {
            previewDecodeMode = host.Settings.PreviewDecodeMode;
            assets.Model.PreviewDecodeMode = previewDecodeMode;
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
        Window.AddMenuCommand(menu, title, new AsyncRelayCommand(() => RunAsync(action),
            () => !closing && (title == "CloseProject" || !Operations.IsEditingRestricted)),
            key.HasValue ? new KeyGesture(key.Value, modifiers) : null);
    }

    private void RestrictEditing(bool restricted)
    {
        // Pins are separate tools, even when docked.
        foreach (var tool in Window.Workbench.Tools.Concat(Window.Workbench.Inspectors).Concat(Window.Workbench.Editors.Values))
        {
            tool.Body.IsEnabled = tool.Footer.IsEnabled = tool.Preview.IsEnabled = !restricted && !closing;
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

    public void Attach(ProjectFile file, ScriptVersion? compiled = null) =>
        AttachPrepared(ProjectAttachment.Create(file, compiled));

    internal void AttachPrepared(ProjectAttachment attachment)
    {
        var file = attachment.File;
        SaveEditorWorkspace();
        history = new();
        saved = backedUp = file.Document;
        saveTime = backupTime = DateTime.UtcNow;
        File = file;
        ProjectId = Guid.NewGuid();
        Revision = 1;
        model.Project = file.Document;
        model.Modified = false;
        observedFiles = attachment.Observed;
        assets.Model.OpeningIndex = attachment.Index;
        Opened?.Invoke();
        // Synchronous hosts expect descriptors to be available before Attach returns.
        // Interactive open and copy supply their background compilation here.
        currentVersion = attachment.Build ?? (ScriptVersion.RequiresCompilation(file.Document)
            ? ScriptVersion.Compile(file.Document.Scripts, resources: file.Document.Resources, graphs: file.Document.Graphs,
                projectDirectory: file.DirectoryPath) : null);
        Changed?.Invoke();
        host.NotifySessionChanged();
        _ = ReloadAsync();
    }

    public void Edit(ProjectDocument document) => Edit(document, null);

    private void Edit(ProjectDocument document, string? projectAction, ImportedFiles? imported = null,
        bool record = true, string? timelineAction = null)
    {
        document = ProjectEditPlan.Complete(Document, document);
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
        var beforeFonts = document;
        if (File is { } file)
        {
            document = ProjectWritePlan.ImportFonts(file with { Document = document }, Document);
        }
        if (record)
        {
            if (projectAction is not null || IsResourceEdit(Document, document))
            {
                RecordProject(Document, document, projectAction ?? "HistoryResource", imported);
            }
            else
            {
                RecordTimeline(Document, timelineAction ?? "HistoryTimeline");
            }
        }
        else
        {
            historyNeedsRebase = true;
        }
        Apply(document, reusePreview: true);
        if (beforeFonts != document)
        {
            historyNeedsRebase = true;
            RememberAssetState();
        }
    }

    private void Apply(ProjectDocument document, bool reusePreview = false, bool switching = false)
    {
        var modified = model.Modified;
        model.Project = document;
        model.Modified = switching ? modified : saved != document;
        if (switching && !modified)
        {
            saved = backedUp = document;
        }
        if (File is not null)
        {
            File = File with { Document = document };
        }
        if (!switching)
        {
            MarkContentChanged();
        }
        Changed?.Invoke();
        host.NotifySessionChanged();
        if (!reusePreview || !TryRefreshFrame(Document))
        {
            _ = ReloadAsync();
        }
    }

    private Task SaveAsync() => SaveAsync(null);

    private async Task SaveAsync(TimelineTemplate? template, bool automatic = false, bool flushCode = true,
        Action? beforeCommit = null, CancellationToken token = default)
    {
        if (flushCode)
        {
            await FlushScriptAsync();
        }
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
        var project = ProjectId;
        var expected = Revision;
        if (await RefreshVariantsAsync())
        {
            // Record each automatic variant merge as one project history entry.
            expected++;
        }
        if (project != ProjectId || expected != Revision || File is null)
        {
            throw new InvalidOperationException(UiLanguage.Get("OpenProjectChanged"));
        }
        var file = File;
        var name = template is null ? "Tasks.SaveProject" : "Tasks.CreateTimeline";
        await Operations.RunAsync(name, async context =>
        {
            if (File != file || project != ProjectId || expected != Revision || pendingDocuments)
            {
                throw new InvalidOperationException(UiLanguage.Get("OpenProjectChanged"));
            }
            var folder = assets.Model.CurrentFolder;
            ProjectFile result;
            try
            {
                if (template is null)
                {
                    using var plan = await Task.Run(() => ProjectWritePlan.Prepare(file, context.CancellationToken));
                    if (File != file || ProjectId != project || Revision != expected || pendingDocuments)
                    {
                        throw new InvalidOperationException(UiLanguage.Get("OpenProjectChanged"));
                    }
                    beforeCommit?.Invoke();
                    context.EnterCommit();
                    result = await Task.Run(() => plan.Commit());
                }
                else
                {
                    result = await Task.Run(() => template.CreateTimeline(file, AssetFolders.RelativePath(file.Document, folder)));
                }
            }
            catch (IOException error) when (error is not ProjectRecoveryException && TimelineFiles.HasExternalChanges(file))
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
            host.NotifySessionChanged();
            saveTime = DateTime.UtcNow;
            context.ReportProgress(new("Tasks.SyncScripts"));
            await SyncScriptProjectAsync(File);
            RememberAssetState();
        }, keepHistory: !automatic, canCancel: token.CanBeCanceled, cancellationToken: token);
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

    private bool HasPendingWork() => host.Tasks.GetSnapshots().Any(task =>
        task.ScopeId == Operations.Id && !task.IsFinished && task.Id != loading?.Id);
}
