using System.Text.Json;
using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioHost
{
    private readonly List<StudioController> sessions = [];
    private readonly string settingsPath;
    internal System.Collections.Concurrent.ConcurrentDictionary<(string Project, Guid Asset), string> LoadedEditorLibraries { get; } = new();

    public StudioHost(string directory)
    {
        AudioLibrary = new(Tasks);
        DirectoryPath = directory;
        WindowState = new(directory);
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
        ApplyTheme();
        Tasks.MaximumConcurrentTasks = Settings.MaximumConcurrentTasks;
    }

    public TimelineAudioLibrary AudioLibrary { get; }
    public string DirectoryPath { get; }
    internal WorkbenchStateStore WindowState { get; }
    public IStudioTaskService Tasks { get; } = new StudioTaskService();
    public UserSettings Settings { get; private set; }
    public string? SettingsError { get; }
    public event Action? SettingsChanged;

    private static UserSettings Normalize(UserSettings settings) => settings with
    {
        EditorPreferenceVersion = 1,
        Theme = settings.Theme ?? new(),
        ExternalTools = settings.ExternalTools ?? new(),
        PluginPreferences = settings.PluginPreferences ?? new(),
        PreviewQuality = PreviewQualitySettings.Parse(settings.PreviewQuality).ToString(),
        PreviewFrameRate = PreviewFrameRates.Normalize(settings.PreviewFrameRate),
        PreviewGpuCacheMiB = PreviewGpuCache.Normalize(settings.PreviewGpuCacheMiB),
        MaximumConcurrentTasks = Math.Clamp(settings.MaximumConcurrentTasks, 1, StudioTaskService.MAX_CONCURRENCY)
    };

    public void Configure(UserSettings settings)
    {
        settings = Normalize(settings);
        var languageChanged = Settings.Language != settings.Language;
        var themeChanged = Settings.Theme != settings.Theme;
        var preferencesChanged = Settings.ExternalTools != settings.ExternalTools ||
            Settings.TimelineEditMode != settings.TimelineEditMode || Settings.TimelineSnap != settings.TimelineSnap ||
            Settings.PluginPreferences != settings.PluginPreferences || Settings.ShowFileExtensions != settings.ShowFileExtensions ||
            Settings.PreviewFrameRate != settings.PreviewFrameRate ||
            Settings.PreviewGpuCacheMiB != settings.PreviewGpuCacheMiB ||
            Settings.PreviewQuality != settings.PreviewQuality || Settings.PreviewDecodeMode != settings.PreviewDecodeMode ||
            Settings.Shortcuts != settings.Shortcuts || Settings.AutoRefreshAssets != settings.AutoRefreshAssets ||
            Settings.ExternalEditor != settings.ExternalEditor || Settings.OpenScriptsExternally != settings.OpenScriptsExternally;
        JsonFile.Write(settingsPath, settings);
        Settings = settings;
        if (themeChanged)
        {
            ApplyTheme();
        }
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
        window.Opened += async (_, _) =>
        {
            if (SettingsError is not null)
            {
                await StudioUi.Choose(window, UiLanguage.Get("PreferencesReadFailed"), SettingsError, UiLanguage.Get("Ok"));
            }
            if (path is not null)
            {
                await session.RunAsync(() => session.OpenProjectAsync(path, false));
            }
            else if (welcome)
            {
                await session.RunAsync(session.WelcomeAsync);
            }
        };
        return window;
    }

    internal Guid InstanceId { get; } = Guid.NewGuid();
    internal McpDesktopAutomation? Automation { get; set; }
    internal StudioController[] Sessions => sessions.Where(s => s.File is not null && s.Window.IsVisible).ToArray();
    internal bool Exiting { get; private set; }
    internal bool Opening => openings.Count != 0;
    internal event Action? SessionsChanged;
    internal event Action? NavigationChanged;

    internal void Register(StudioController studio)
    {
        WindowState.Track(studio.Window);
        sessions.Add(studio);
        studio.Window.Opened += (_, _) => NotifySessionChanged();
        studio.Window.Closed += (_, _) =>
        {
            sessions.Remove(studio);
            NotifySessionChanged();
            NavigationChanged?.Invoke();
        };
    }

    internal void NotifySessionChanged() => SessionsChanged?.Invoke();

    internal async Task<bool> RequestExitAsync()
    {
        if (Exiting)
        {
            return false;
        }
        Exiting = true;
        var prepared = new List<StudioController>();
        var committed = false;
        try
        {
            foreach (var session in Sessions)
            {
                if (!await session.PrepareCloseAsync(UnsavedPolicy.Ask))
                {
                    return false;
                }
                prepared.Add(session);
            }
            foreach (var session in prepared)
            {
                if (!await session.FinishClosePreparationAsync())
                {
                    return false;
                }
            }
            if (prepared.Any(s => !s.CanFinishClose))
            {
                return false;
            }
            committed = true;
            foreach (var session in prepared)
            {
                await session.CommitCloseAsync();
            }
            return true;
        }
        finally
        {
            if (!committed)
            {
                Exiting = false;
                foreach (var session in prepared)
                {
                    session.CancelClose();
                }
                NavigationChanged?.Invoke();
            }
        }
    }
}
