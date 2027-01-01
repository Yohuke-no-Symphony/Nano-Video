using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

// This component runs only inside the app started by PublishedMcpProbe. All SDK calls come from the parent process.
internal static class PublishedMcpUi
{
    internal static async Task RunAsync(string directory)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var token = timeout.Token;
        while (Avalonia.Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime)
        {
            await Task.Delay(50, token);
        }
        await Dispatcher.UIThread.InvokeAsync(() => OperateAsync(directory, token));
    }

    private static async Task OperateAsync(string directory, CancellationToken token)
    {
        var desktop = (IClassicDesktopStyleApplicationLifetime)Avalonia.Application.Current!.ApplicationLifetime!;
        var signals = new PublishedMcpSignals(directory, token);
        async Task Wait(Func<bool> ready)
        {
            while (!ready())
            {
                await Task.Delay(35, token);
            }
        }
        async Task Capture(Window window, string name)
        {
            await Task.Delay(125, token);
            window.UpdateLayout();
            using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1), new(96, 96));
            bitmap.Render(window);
            bitmap.Save(Path.Combine(directory, name + ".png"), PngBitmapEncoderOptions.Default);
        }
        await Wait(() => desktop.MainWindow is WelcomeWindow { IsVisible: true });
        var welcome = (WelcomeWindow)desktop.MainWindow!;
        var host = ((WelcomeViewModel)welcome.DataContext!).Host;
        Check(host.Sessions.Length == 0 && host.DirectoryPath == Path.Combine(directory, "Profile"), "wrong profile");
        var config = Path.Combine(directory, "Claude", ".claude.json");
        async Task Preferences(WelcomeWindow owner, bool revoke)
        {
            var settings = owner.GetVisualDescendants().OfType<Button>()
                .Single(item => item.GetVisualDescendants().OfType<WorkbenchIcon>().Any(icon => icon.Kind == "Settings"));
            settings.RaiseEvent(new(Button.ClickEvent));
            await Wait(() => owner.OwnedWindows.OfType<PreferencesWindow>().Any());
            var window = owner.OwnedWindows.OfType<PreferencesWindow>().Single();
            window.Pages.SelectedItem = window.McpTab;
            var model = window.Mcp;
            while (!model.Listening)
            {
                await Task.Delay(90, token);
                await model.RefreshAsync(true);
            }
            var codexConfig = Path.Combine(directory, "Codex", "config.toml");
            var codex = File.Exists(codexConfig);
            McpHarnessRow Row(string client = "claude")
            {
                var row = model.Clients.Single(row => row.Installation.Id == client);
                var path = client == "claude" ? config : codexConfig;
                Check(row.Installation.ConfigPath == path && row.CanRegister, "client path isolation");
                return row;
            }
            if (!revoke)
            {
                window.McpView.RequirementsEditor.Text = PublishedMcpProbe.REQUIREMENTS;
                Check(await model.FlushAsync(), "requirements not saved");
                await ((IAsyncRelayCommand)Row().Register).ExecuteAsync(Row());
                Check(Row().CanRevoke && File.Exists(config), "test client registration failed");
                await ((IAsyncRelayCommand)Row().InstallSkill).ExecuteAsync(Row());
                await model.RefreshAsync();
                Check(!Row().CanInstallSkill && !model.HasError, "Skill installation failed");
                if (codex)
                {
                    await ((IAsyncRelayCommand)Row("codex").Register).ExecuteAsync(Row("codex"));
                    Check(Row("codex").CanRevoke && !model.HasError, "Codex registration failed");
                }
                await Capture(window, "registration");
            }
            else
            {
                Check(Row().CanRevoke && Row().Status == UiLanguage.Get("Settings.McpConnected"), "not connected");
                await Capture(window, "connected");
                await ((IAsyncRelayCommand)Row().Revoke).ExecuteAsync(Row());
                Check(!Row().CanRevoke, "revoke failed");
                if (codex)
                {
                    await ((IAsyncRelayCommand)Row("codex").Revoke).ExecuteAsync(Row("codex"));
                    Check(!Row("codex").CanRevoke && !model.HasError, "Codex revoke failed");
                }
            }
            window.Close();
            await Wait(() => !window.IsVisible);
        }

        await Task.Delay(200, token);
        await Preferences(welcome, false);
        signals.Complete("registered");
        await signals.AwaitAsync("open-project");
        var path = Path.Combine(directory, "A", "A.nvproj");
        async Task Open(bool cancel)
        {
            var opening = welcome.StartAsync(path);
            await Wait(() => welcome.OwnedWindows.Any(window => window.Title == UiLanguage.Get("MissingProjectMedia")) ||
                opening.IsCompleted);
            var dialog = welcome.OwnedWindows.Single(window => window.Title == UiLanguage.Get("MissingProjectMedia"));
            if (cancel)
            {
                await Capture(dialog, "missing-media");
            }
            var label = UiLanguage.Get(cancel ? "Cancel" : "OpenAnyway");
            var action = dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Content?.ToString() == label);
            action.Command!.Execute(action.CommandParameter);
            await opening;
        }
        await Open(true);
        Check(welcome.IsVisible && host.Sessions.Length == 0, "cancelled open replaced workspace");
        await Open(false);
        var a = host.Sessions.Single();
        Check(a.File?.Path == path, "unexpected A path");
        signals.Complete("opened");
        await signals.AwaitAsync("relinked");
        var editor = Transport(a).Editor;
        var track = a.Document.Sequence.Tracks.Single(item => item.Clips.First().Text != null);
        var first = track.Clips.First();
        editor.Select(new(track.Id, first.Id));
        if (editor.Rows.All(row => row.Clip?.Id != first.Id))
        {
            editor.ToggleExpanded(track.Id);
        }
        var transform = editor.Rows.First(row => row.Clip?.Id == first.Id && row.Property is null);
        if (!editor.ChannelsOpen(transform))
        {
            editor.ToggleChannels(transform);
        }
        var channel = editor.Rows.Single(row => row.Clip?.Id == first.Id && row.Property == nameof(ClipTransform.Opacity));
        editor.AddKey(channel, .1);
        Check(a.Modified && HasManualKey(a), "manual key not recorded");
        await Capture(a.Window, "manual-key");
        signals.Complete("key-added");
        await signals.AwaitAsync("switch-window");
        var b = host.Sessions.Single(item => item != a);
        StudioHost.Activate(b.Window);
        await Wait(() => b.Window.IsVisible && b.Window.Bounds.Width > 0);
        // An inactive macOS login session cannot grant foreground activation. Verify Avalonia's keyboard focus.
        var target = b.Window.GetVisualDescendants().OfType<Button>().First(item =>
            item.IsEffectivelyVisible && item.IsEffectivelyEnabled && item.Focusable);
        Check(target.Focus() && b.Window.IsKeyboardFocusWithin && !a.Window.IsKeyboardFocusWithin, "B did not get keyboard focus");
        await Capture(b.Window, "focused-b");
        Check(a.Modified && HasManualKey(a), "A was reset by B");
        signals.Complete("switched");
        await signals.AwaitAsync("verify-undo");
        Check(HasManualKey(a) && Texts(a).SequenceEqual(["A", "B"]), "undo did not preserve earlier edit");
        Check(!b.Modified && b.Document.Name == "B", "B was modified");
        signals.Complete("undo-ok");
        await signals.AwaitAsync("verify-reopen");
        var reopened = host.Sessions.Single(item => item.File?.Path == path);
        Check(HasManualKey(reopened) && Texts(reopened).SequenceEqual(["Opening", "Ending"]), "reopen lost key or titles");
        var playback = Transport(reopened);
        playback.SelectQuality(PreviewQuality.Quarter);
        await Wait(() => playback.CanPlay);
        playback.Toggle();
        await Wait(() => playback.Playing && playback.PreviewDivisor == 4);
        signals.Complete("quarter");
        await Capture(reopened.Window, "quarter-preview");
        await signals.AwaitAsync("verify-welcome");
        await Wait(() => desktop.MainWindow is WelcomeWindow { IsVisible: true });
        var last = desktop.Windows.OfType<WelcomeWindow>().Single();
        Check(host.Sessions.Length == 0, "last window did not close");
        await Capture(last, "returned");
        await Preferences(last, true);
        signals.Complete("revoked");
        await signals.AwaitAsync("exit");
        last.Close();
    }

    private static bool HasManualKey(StudioController studio) => studio.Document.Sequence.Tracks
        .SelectMany(track => track.Clips).First(clip => clip.Text != null).Curves
        .Any(curve => curve.Property == nameof(ClipTransform.Opacity) && curve.Keys is [{ Time: .1 }]);

    private static IEnumerable<string> Texts(StudioController studio) =>
        studio.Document.Sequence.Tracks.SelectMany(track => track.Clips).Where(clip => clip.Text != null)
            .Select(clip => clip.Text!.Content);

    private static PlaybackViewModel Transport(StudioController studio) =>
        (PlaybackViewModel)((PreviewPanel)studio.Window.Workbench.Tools.Single(tool =>
            tool.Panel == WorkbenchPanel.Preview).Body.Content!).DataContext!;

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }
}
