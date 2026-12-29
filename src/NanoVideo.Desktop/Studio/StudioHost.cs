using System.Text.Json;
using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed class StudioHost
{
    private readonly List<StudioController> sessions = [];
    private readonly string settingsPath;

    public StudioHost(string directory)
    {
        AudioLibrary = new(Tasks);
        DirectoryPath = directory;
        settingsPath = Path.Combine(directory, "settings.json");
        try
        {
            Settings = File.Exists(settingsPath) ? JsonFile.Read<UserSettings>(settingsPath) : new();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            Settings = new();
            SettingsError = ex.Message;
        }
        if (Settings.EditorPreferenceVersion == 0 && !Settings.OpenScriptsExternally && string.IsNullOrEmpty(Settings.ExternalEditor))
        {
            Settings = Settings with { OpenScriptsExternally = true, ExternalEditor = "auto" };
        }
        Settings = Normalize(Settings);
        Tasks.MaximumConcurrentTasks = Settings.MaximumConcurrentTasks;
    }

    public TimelineAudioLibrary AudioLibrary { get; }
    public string DirectoryPath { get; }
    public IStudioTaskService Tasks { get; } = new StudioTaskService();
    public UserSettings Settings { get; private set; }
    public string? SettingsError { get; }
    public event Action? SettingsChanged;

    private static UserSettings Normalize(UserSettings settings) => settings with
    {
        EditorPreferenceVersion = 1,
        MaximumConcurrentTasks = Math.Clamp(settings.MaximumConcurrentTasks, 1, StudioTaskService.MAX_CONCURRENCY)
    };

    public void Configure(UserSettings settings)
    {
        settings = Normalize(settings);
        var languageChanged = Settings.Language != settings.Language;
        var preferencesChanged = Settings.Shortcuts != settings.Shortcuts || Settings.AutoRefreshAssets != settings.AutoRefreshAssets ||
            Settings.ExternalEditor != settings.ExternalEditor || Settings.OpenScriptsExternally != settings.OpenScriptsExternally;
        JsonFile.Write(settingsPath, settings);
        Settings = settings;
        Tasks.MaximumConcurrentTasks = settings.MaximumConcurrentTasks;
        if (languageChanged)
        {
            UiLanguage.Use(settings.Language);
        }
        if (preferencesChanged || languageChanged)
        {
            SettingsChanged?.Invoke();
        }
    }

    public MainWindow Create(string? path = null, bool welcome = false)
    {
        var window = App.CreateMainWindow();
        var session = new StudioController(window, this);
        sessions.Add(session);
        window.Closed += (_, _) => sessions.Remove(session);
        window.Opened += async (_, _) =>
        {
            if (SettingsError is not null)
            {
                await StudioUi.Choose(window, UiLanguage.Get("PreferencesReadFailed"), SettingsError, UiLanguage.Get("Ok"));
            }
            if (path is not null)
            {
                await session.RunAsync(() => OpenAsync(session, path, false));
            }
            else if (welcome)
            {
                await session.RunAsync(session.WelcomeAsync);
            }
        };
        return window;
    }

    public async Task OpenAsync(StudioController current, string path, bool newWindow)
    {
        var absolute = Path.GetFullPath(path);
        var timeline = absolute.EndsWith(".nvtimeline", StringComparison.OrdinalIgnoreCase);
        if (await ActivateExistingAsync(absolute, null))
        {
            return;
        }
        if (newWindow && !timeline)
        {
            Create(path).Show();
            return;
        }

        var refresh = Settings.AutoRefreshAssets;
        var (file, build) = await current.Operations.RunAsync("Tasks.OpenProject", context => Task.Run(() =>
        {
            var token = context.CancellationToken;
            var loaded = ProjectStore.Open(absolute);
            token.ThrowIfCancellationRequested();
            if (refresh && loaded.Document.TimelineFiles.Length > 0)
            {
                context.ReportProgress(new("Tasks.RefreshAssets"));
                loaded = AssetDisk.Refresh(loaded);
            }
            ScriptVersion? compiled = null;
            if (loaded.Document.Scripts.Length > 0)
            {
                context.ReportProgress(new("Tasks.CompileScripts"));
                compiled = ScriptVersion.Compile(loaded.Document.Scripts, token, loaded.Document.Resources);
            }
            token.ThrowIfCancellationRequested();
            return (loaded, compiled);
        }, context.CancellationToken), canCancel: true, resource: absolute);
        if (!sessions.Contains(current) || await ActivateExistingAsync(file.Path, timeline ? file.Document.TimelineId : null))
        {
            return;
        }
        if (newWindow)
        {
            var window = Create();
            current = sessions.Single(item => item.Window == window);
            window.Show();
        }
        if (await current.CanReplaceAsync() && sessions.Contains(current))
        {
            current.Attach(file, build);
            Configure(Settings.Opened(file));
            await current.RequestProjectTrustAsync();
        }
    }

    private async Task<bool> ActivateExistingAsync(string path, Guid? timeline)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var existing = sessions.FirstOrDefault(item => string.Equals(item.File?.Path, path, comparison));
        if (existing is null)
        {
            return false;
        }
        if (existing.Window.WindowState == WindowState.Minimized)
        {
            existing.Window.WindowState = WindowState.Normal;
        }
        if (timeline.HasValue)
        {
            await existing.SwitchTimelineAsync(timeline.Value);
        }
        existing.Window.Activate();
        return true;
    }
}
