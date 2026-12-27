using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Input;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.ViewModels;
using VisualMusic.Desktop.Views;
using VisualMusic.Desktop.Workbench;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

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
        Menu("文件", "欢迎页与最近工程", WelcomeAsync);
        Menu("文件", "新建工程…", () => CreateAsync(false), Key.N);
        Menu("文件", "打开工程…", () => OpenPickerAsync(false), Key.O);
        Menu("文件", "在新窗口打开…", () => OpenPickerAsync(true));
        Menu("文件", "保存", SaveAsync, Key.S);
        Menu("文件", "另存为…", () => CreateAsync(true), Key.S, true);
        Menu("文件", "导入素材…", ImportAsync, Key.I);
        Menu("文件", "收集项目素材", CollectAsync);
        Menu("文件", "从备份恢复…", RecoverAsync);
        Menu("文件", "偏好设置…", SettingsAsync);
        Menu("编辑", "撤销", () => RestoreHistory(true), Key.Z);
        Menu("编辑", "重做", () => RestoreHistory(false), Key.Z, true);
        Window.SetPanel(WorkbenchPanel.Assets, CreateAssets());
        InitializeGraph();
        InitializeCode();
        InitializeScriptProjects();
        InitializeLibrary();
        InitializePlayback();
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

    private void Menu(string menu, string title, Func<Task> action, Key? key = null, bool shift = false)
    {
        var modifiers = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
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
                await Choose(Window, "操作未完成", error.Message, "确定");
            }
        }
    }

    public void Attach(ProjectFile file)
    {
        if (file.Document.Graph is null)
        {
            file = file with { Document = file.Document with { Graph = Graph.NodeCatalog.Default() } };
        }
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
        document = AssetFolders.Prune(document);
        if (document == Document)
        {
            return;
        }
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

    private Task RestoreHistory(bool undo)
    {
        Apply(undo ? history.Undo(Document) : history.Redo(Document));
        return Task.CompletedTask;
    }

    private async Task SaveAsync()
    {
        if (File is null)
        {
            await CreateAsync(true);
            return;
        }
        ProjectStore.Save(File);
        saved = Document;
        model.Modified = false;
        saveTime = DateTime.UtcNow;
        await SaveWorkspaceAsync();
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
        if (model.Modified && (now - saveTime).TotalMinutes >= host.Settings.AutoSaveMinutes)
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
            Title = "恢复工程快照",
            SuggestedStartLocation = await Window.StorageProvider.TryGetFolderFromPathAsync(
                new Uri(Path.Combine(File.DirectoryPath, "backup"))),
            FileTypeFilter = [new("工程备份") { Patterns = ["*.vmusic"] }]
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
        var choice = await Choose(Window, "工程尚未保存", $"保存对「{Document.Name}」的修改？", "保存", "放弃更改", "取消");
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
