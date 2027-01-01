using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Automation;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Startup;

internal sealed class DesktopStartupCoordinator
{
    private readonly StudioHost host;
    private readonly Action<Window> setMain;
    private readonly Action quit;
    private bool exiting;

    public DesktopStartupCoordinator(StudioHost host, IClassicDesktopStyleApplicationLifetime desktop)
        : this(host, window => desktop.MainWindow = window, () => desktop.Shutdown())
    {
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        desktop.ShutdownRequested += OnShutdownRequested;
        _ = new McpDesktopAutomation(host, this);
    }

    internal DesktopStartupCoordinator(StudioHost host, Action<Window> setMain, Action quit)
    {
        this.host = host;
        this.setMain = setMain;
        this.quit = quit;
        host.NavigationChanged += UpdateWindows;
        host.WelcomeOwner = ShowWelcome;
    }

    internal WelcomeWindow? Welcome { get; private set; }

    public async Task StartAsync(string? path)
    {
        if (path is null)
        {
            ShowWelcome();
        }
        else
        {
            ProjectOpenResult result;
            try
            {
                result = await host.OpenAsync(null, path, false);
            }
            catch (Exception error)
            {
                result = new(ProjectOpenStatus.Failed, Error: error.Message);
            }
            if (!exiting && !result.Success)
            {
                var model = (WelcomeViewModel)ShowWelcome().DataContext!;
                model.Error = result.Error ?? "";
                model.ErrorDetail = result.Detail ?? result.Error;
            }
        }
        if (!exiting && host.SettingsError is { } errorText && (Welcome as Window ?? host.Sessions.FirstOrDefault()?.Window) is { } owner)
        {
            await StudioUi.Choose(owner, UiLanguage.Get("PreferencesReadFailed"), errorText, UiLanguage.Get("Ok"));
        }
    }

    private void UpdateWindows()
    {
        if (exiting || host.Exiting)
        {
            return;
        }
        if (host.Sessions.FirstOrDefault() is { } active)
        {
            setMain(active.Window);
            Welcome?.Close();
        }
        else if (!host.Opening)
        {
            ShowWelcome();
        }
    }

    private WelcomeWindow ShowWelcome()
    {
        if (Welcome is not null)
        {
            StudioHost.Activate(Welcome);
            return Welcome;
        }
        var welcome = new WelcomeWindow { DataContext = new WelcomeViewModel(host) };
        host.WindowState.Track(welcome, welcome: true);
        Welcome = welcome;
        welcome.Closed += (_, _) =>
        {
            Welcome = null;
            host.NotifySessionChanged();
            if (!exiting && host.Sessions.Length == 0)
            {
                _ = RequestExitAsync();
            }
        };
        setMain(welcome);
        welcome.Show();
        host.NotifySessionChanged();
        return welcome;
    }

    private void OnShutdownRequested(object? sender, ShutdownRequestedEventArgs args)
    {
        if (!exiting || host.Sessions.Length != 0)
        {
            args.Cancel = true;
            Dispatcher.UIThread.Post(() => _ = RequestExitAsync());
        }
    }

    internal async Task<bool> RequestExitAsync()
    {
        if (exiting)
        {
            return false;
        }
        exiting = true;
        try
        {
            if (await host.RequestExitAsync())
            {
                Welcome?.Close();
                if (host.Automation is { } automation)
                {
                    await automation.DisposeAsync();
                }
                quit();
                return true;
            }
        }
        catch (Exception error)
        {
            if (host.Sessions.FirstOrDefault()?.Window is { } owner)
            {
                await StudioUi.Choose(owner, UiLanguage.Get("ActionFailed"), error.Message, UiLanguage.Get("Ok"));
            }
        }
        exiting = false;
        UpdateWindows();
        return false;
    }
}
