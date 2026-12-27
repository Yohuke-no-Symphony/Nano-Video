using System.Text.Json;
using Avalonia.Controls;
using VisualMusic.Application.Projects;
using VisualMusic.Desktop.Views;

namespace VisualMusic.Desktop.Studio;

internal sealed class StudioHost
{
    private readonly List<StudioController> sessions = [];
    private readonly string settingsPath;

    public StudioHost(string directory)
    {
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
    }

    public string DirectoryPath { get; }
    public UserSettings Settings { get; private set; }
    public string? SettingsError { get; }
    public event Action? SettingsChanged;

    public void Configure(UserSettings settings)
    {
        var languageChanged = Settings.Language != settings.Language;
        var preferencesChanged = Settings.Shortcuts != settings.Shortcuts || Settings.AutoRefreshAssets != settings.AutoRefreshAssets ||
            Settings.ExternalEditor != settings.ExternalEditor || Settings.OpenScriptsExternally != settings.OpenScriptsExternally;
        JsonFile.Write(settingsPath, settings);
        Settings = settings;
        if (languageChanged)
        {
            Workbench.UiLanguage.Use(settings.Language);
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
                await StudioUi.Choose(window, "读取偏好设置失败", SettingsError, "确定");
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
        var requested = absolute.EndsWith(".vmtimeline", StringComparison.OrdinalIgnoreCase) ? ProjectStore.Open(absolute) : null;
        absolute = requested?.Path ?? absolute;
        var comparer = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var existing = sessions.FirstOrDefault(item => string.Equals(item.File?.Path, absolute, comparer));
        if (existing is not null)
        {
            if (existing.Window.WindowState == WindowState.Minimized)
            {
                existing.Window.WindowState = WindowState.Normal;
            }
            if (requested is not null)
            {
                await existing.SwitchTimelineAsync(requested.Document.TimelineId);
            }
            existing.Window.Activate();
            return;
        }
        if (newWindow)
        {
            Create(path).Show();
            return;
        }

        var file = requested ?? ProjectStore.Open(absolute);
        if (Settings.AutoRefreshAssets && file.Document.TimelineFiles.Length > 0)
        {
            file = await Task.Run(() => AssetDisk.Refresh(file));
            if (!sessions.Contains(current))
            {
                return;
            }
        }
        if (await current.CanReplaceAsync())
        {
            current.Attach(file);
            Configure(Settings.Opened(file));
            await current.RequestProjectTrustAsync();
        }
    }
}
