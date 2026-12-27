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

    public void Configure(UserSettings settings)
    {
        JsonFile.Write(settingsPath, settings);
        Settings = settings;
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
        var comparer = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var existing = sessions.FirstOrDefault(item => string.Equals(item.File?.Path, absolute, comparer));
        if (existing is not null)
        {
            if (existing.Window.WindowState == WindowState.Minimized)
            {
                existing.Window.WindowState = WindowState.Normal;
            }
            existing.Window.Activate();
            return;
        }
        if (newWindow)
        {
            Create(absolute).Show();
            return;
        }

        var file = ProjectStore.Open(absolute);
        if (await current.CanReplaceAsync())
        {
            current.Attach(file);
            Configure(Settings.Opened(file));
        }
    }
}
