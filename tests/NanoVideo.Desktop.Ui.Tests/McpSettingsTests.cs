using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Mcp.Protocol;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class McpSettingsTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nanovideo-mcp-settings-");
    private readonly TestMcpSettingsService service = new();
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private McpSettingsViewModel Model() => new(service, root.FullName)
    {
        Discover = () => TestMcpSettingsService.Discover(root.FullName)
    };

    [AvaloniaFact]
    public async Task SearchingForPortOnlyLoadsServiceAfterConfirmationAndPreservesLostFocusSave()
    {
        var window = new PreferencesWindow(new StudioHost(root.FullName), mcpService: service);
        var scans = 0;
        window.Mcp.Discover = () =>
        {
            Interlocked.Increment(ref scans);
            return TestMcpSettingsService.Discover(root.FullName);
        };
        try
        {
            window.Show();
            window.SearchBox.Focus();
            window.SearchBox.Text = UiLanguage.Get("Settings.McpPort");
            window.UpdateLayout();
            Assert.Equal(0, scans);
            Assert.False(window.Mcp.Ready);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
            await window.Mcp.EnsureReadyAsync();
            window.UpdateLayout();
            Assert.Same(window.McpTab, window.Pages.SelectedItem);
            Assert.Contains("preference-match", window.McpView.PortInput.Classes);
            Assert.True(scans > 0);
            Assert.Equal(0, service.Writes);
            window.McpView.PortInput.Focus();
            window.McpView.PortInput.Text = "31211";
            window.SearchBox.Focus();
            Assert.Equal(31211, service.Settings.Port);
            Assert.Equal(1, service.Writes);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ConflictingWindowsKeepDraftUntilAnExplicitChoiceAndPreserveUnrelatedSettings()
    {
        using var first = Model();
        using var second = Model();
        await first.EnsureReadyAsync();
        await second.EnsureReadyAsync();
        first.Port = "30100";
        first.Requirements = "# First";
        second.Requirements = "# Second";
        Assert.True(await first.FlushAsync(false));
        Assert.False(await second.FlushAsync());
        Assert.True(second.Conflict);
        Assert.Equal("# Second", second.Requirements);
        Assert.Equal("# First", service.Settings.CreationRequirements);
        Assert.True(await second.FlushAsync(keepDraft: true));
        Assert.Equal("# Second", service.Settings.CreationRequirements);
        Assert.False(service.Settings.Enabled);
        Assert.Equal(30100, service.Settings.Port);
        Assert.Equal(2, service.Settings.RequirementsRevision);
        first.Requirements = "# Unsaved";
        await first.RefreshAsync();
        Assert.True(first.Conflict);
        await first.RefreshAsync(discard: true);
        Assert.Equal("# Second", first.Requirements);
        Assert.False(first.Conflict);
        Assert.False(first.Dirty);
    }

    [AvaloniaFact]
    public async Task DebounceCollapsesRapidInputAndKeepsLaterKeystrokesAndPortDraft()
    {
        using var model = Model();
        await model.RefreshAsync();
        model.Port = "4";
        model.Requirements = "1";
        model.Requirements = "12";
        model.Requirements = "123";
        await Task.Delay(650, TestContext.Current.CancellationToken);
        Assert.Equal(1, service.Writes);
        Assert.Equal("123", service.Settings.CreationRequirements);
        Assert.Equal("4", model.Port);
        Assert.Equal(McpPreferences.DEFAULT_PORT, service.Settings.Port);
        var delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Delay = delay.Task;
        model.Requirements = "In progress";
        var saving = model.FlushAsync();
        model.Requirements = "Final";
        delay.SetResult();
        Assert.True(await saving);
        Assert.Equal("Final", model.Requirements);
        Assert.True(model.Dirty);
        Assert.True(await model.FlushAsync());
        Assert.Equal("Final", service.Settings.CreationRequirements);
        model.Requirements = "";
        Assert.True(await model.FlushAsync());
        Assert.Equal("", service.Settings.CreationRequirements);
    }

    [AvaloniaFact]
    public async Task OccupiedPortAndFailedWritesKeepSettingsAndAllowRetryOrExplicitDiscard()
    {
        using var model = Model();
        await model.RefreshAsync();
        var previous = model.Endpoint;
        model.Port = "65536";
        Assert.False(await model.FlushAsync());
        Assert.Equal(previous, model.Endpoint);
        service.Failure = new McpOperationException("port_unavailable", "Busy.");
        model.Port = "31420";
        model.Requirements = "Keep this draft";
        Assert.False(await model.FlushAsync());
        Assert.Equal(previous, model.Endpoint);
        Assert.Equal("Keep this draft", model.Requirements);
        service.Failure = new IOException();
        Assert.False(await model.FlushAsync());
        Assert.True(model.CanDiscard);
        Assert.Equal("Keep this draft", model.Requirements);
        service.Failure = null;
        Assert.True(await model.FlushAsync());
        Assert.Equal("Keep this draft", service.Settings.CreationRequirements);
        model.Requirements = "Another draft";
        service.Failure = new IOException();
        Assert.False(await model.FlushAsync());
        model.Discard();
        Assert.Equal("Keep this draft", model.Requirements);
        Assert.False(model.NeedsFlush);
    }

    [AvaloniaFact]
    public async Task NarrowWindowEditorSupportsKeyboardAndCloseWaitsForLastSave()
    {
        var host = new StudioHost(root.FullName);
        var window = new PreferencesWindow(host, mcpService: service);
        window.Mcp.Discover = () => TestMcpSettingsService.Discover(root.FullName);
        window.Width = window.MinWidth;
        window.Height = window.MinHeight;
        window.Show();
        window.Pages.SelectedItem = window.McpTab;
        await window.Mcp.EnsureReadyAsync();
        var view = window.McpView;
        Assert.True(view.RequirementsEditor.ShowLineNumbers);
        var height = view.EditorBorder.Height;
        view.ResizeHandle.Focus();
        window.KeyPress(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Down, RawInputModifiers.None, PhysicalKey.None, null);
        Assert.True(view.EditorBorder.Height > height);
        view.PortInput.Focus();
        view.PortInput.Text = "31211";
        window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.None, null);
        Assert.Equal(31211, service.Settings.Port);
        var delay = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        service.Delay = delay.Task;
        view.RequirementsEditor.Text = "# Last edit";
        window.Close();
        Assert.True(window.IsVisible);
        delay.SetResult();
        while (window.IsVisible)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
        Assert.Equal("# Last edit", service.Settings.CreationRequirements);
    }

    [AvaloniaFact]
    public async Task ClientsRetainRegistrationWhenDisabledAndInstallSkillIndependently()
    {
        using var model = Model();
        service.Clients.Add(new("workbuddy", service.Settings.Port, false));
        await model.RefreshAsync();
        Assert.Equal(4, model.VisibleClients.Count());
        model.ShowAll = true;
        Assert.Equal(6, model.VisibleClients.Count());
        Assert.True(await model.FlushAsync(false));
        var codex = model.Clients.Single(row => row.Installation.Id == "codex");
        Assert.False(codex.Register.CanExecute(codex));
        Assert.True(codex.InstallSkill.CanExecute(codex));
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(codex.InstallSkill).ExecuteAsync(codex);
        Assert.True(File.Exists(Path.Combine(codex.Installation.SkillDirectory, "nanovideo-mcp", "SKILL.md")));
        Assert.False(File.Exists(codex.Installation.ConfigPath));
        Assert.Single(service.Clients);
        Assert.True(await model.FlushAsync(true));
        codex = model.Clients.Single(row => row.Installation.Id == "codex");
        Assert.True(codex.Register.CanExecute(codex));
        Assert.False(codex.InstallSkill.CanExecute(codex));
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(codex.Register).ExecuteAsync(codex);
        codex = model.Clients.Single(row => row.Installation.Id == "codex");
        Assert.True(codex.CanRevoke);
        Assert.Equal(UiLanguage.Get("Settings.McpRegistered"), codex.Status);
        model.Port = "30211";
        Assert.True(await model.FlushAsync());
        Assert.Equal(UiLanguage.Get("Settings.McpNeedsUpdate"),
            model.Clients.Single(row => row.Installation.Id == "codex").Status);
        await Assert.IsAssignableFrom<IAsyncRelayCommand>(codex.Revoke).ExecuteAsync(codex);
        Assert.Equal("workbuddy", Assert.Single(service.Clients).ClientId);
    }

    [Fact]
    public async Task FailedRegistrationRestoresExistingConfigurationOrRemovesNewEntryForEveryHarness()
    {
        var registration = new McpHarnessRegistration(service, new(root.FullName));
        service.Failure = new IOException();
        foreach (var client in McpHarnessDiscovery.Read(root.FullName, root.FullName, _ => null))
        {
            var installation = client with { Installed = true };
            await Assert.ThrowsAsync<IOException>(() => registration.RegisterAsync(installation, service.Settings, Token));
            Assert.False(File.Exists(installation.ConfigPath));
            var original = Path.GetExtension(installation.ConfigPath) switch
            {
                ".json" => """{"mcpServers":{"aeginext":{"type":"http"}}}""",
                ".toml" => "[mcp_servers.aeginext]\nurl = 'http://127.0.0.1:17865/mcp'\n",
                _ => "- id: aeginext-mcp\n  config:\n    serverName: aeginext\n"
            };
            File.WriteAllText(installation.ConfigPath, original);
            await Assert.ThrowsAsync<IOException>(() => registration.RegisterAsync(installation, service.Settings, Token));
            Assert.Equal(original, File.ReadAllText(installation.ConfigPath));
            service.Failure = null;
            await registration.RegisterAsync(installation, service.Settings, Token);
            Assert.Contains("aeginext", File.ReadAllText(installation.ConfigPath));
            await registration.RevokeAsync(installation, Token);
            Assert.Contains("aeginext", File.ReadAllText(installation.ConfigPath));
            Assert.DoesNotContain("nanovideo", File.ReadAllText(installation.ConfigPath));
            service.Failure = new IOException();
        }
    }

    public void Dispose() => root.Delete(true);
}
