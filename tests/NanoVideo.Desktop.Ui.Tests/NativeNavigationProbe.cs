using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class NativeNavigationProbe
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is not [_, "--native" or "--headless"])
        {
            return 2;
        }
        var output = Directory.CreateDirectory(args[0]);
        var folder = Directory.CreateTempSubdirectory("nv-navigation-");
        using var quit = new CancellationTokenSource(TimeSpan.FromSeconds(75));
        var result = 1;
        try
        {
            var app = AppBuilder.Configure<App>();
            if (args[1] == "--headless")
            {
                app.UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });
            }
            else
            {
                app.UsePlatformDetect();
            }
            app.SetupWithoutStarting();
            var host = new StudioHost(folder.FullName);
            var startup = new DesktopStartupCoordinator(host, _ => { }, () => { });
            Dispatcher.UIThread.Post(async () =>
            {
                try
                {
                    await CaptureAsync(host, startup, output.FullName, quit.Token);
                    result = 0;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                }
                finally
                {
                    foreach (var session in host.Sessions)
                    {
                        await session.RequestCloseAsync(UnsavedPolicy.Discard);
                    }
                    startup.Welcome?.Close();
                    quit.Cancel();
                }
            });
            Dispatcher.UIThread.MainLoop(quit.Token);
            return result;
        }
        finally
        {
            folder.Delete(true);
        }
    }

    private static async Task CaptureAsync(StudioHost host, DesktopStartupCoordinator startup, string output, CancellationToken token)
    {
        var first = ProjectCreationService.Create(host.DirectoryPath, ProjectDocument.CreateDefault("First"));
        var second = ProjectCreationService.Create(host.DirectoryPath, ProjectDocument.CreateDefault("Second"));
        var broken = ProjectCreationService.Create(host.DirectoryPath, ProjectDocument.CreateDefault("Broken"));
        File.WriteAllText(broken.Path, "{");
        var history = host.Settings.Opened(first).Opened(second).Opened(broken);
        host.Configure(history with
        {
            Recent = history.Recent.Select(row => row.Path == first.Path
                ? row with { Name = "NightMelody", Pinned = true }
                : row.Path == second.Path ? row with { Name = "月光交响曲" } : row).ToArray()
        });
        await startup.StartAsync(null);
        var home = startup.Welcome!;
        Assert.True(home.IsVisible);
        Assert.Empty(host.Sessions);
        var source = await NightVoyage.CreateAsync(host.DirectoryPath, includeCode: true, token: token);
        var clip = source.Document.Sequence.Tracks.SelectMany(track => track.Clips).Single(item => item.Components.Length > 0);
        var entry = EffectGraphs.Create(GraphKind.Filter, "Signal");
        var plan = LayerEffectBuilder.Extract(source.Document, clip.Id, entry, LayerEffectSelection.From(clip));
        var package = Path.Combine(host.DirectoryPath, "Signal.nvpackage");
        AssetPackage.Export(source with { Document = plan.Apply(false) }, [entry.Id], package, token: token);
        var review = AssetPackage.Open(package, token).Review(source, token: token);
        Assert.True(review.Package.ContainsCode);
        foreach (var language in UiLanguage.Packs)
        {
            UiLanguage.Use(language.LanguageID);
            await home.StartAsync(broken.Path);
            Assert.Equal(UiLanguage.Get("OpenInvalidJson"), Assert.IsType<WelcomeViewModel>(home.DataContext).Error);
            await SaveAsync(home, output, $"welcome-{language.LanguageID}", token);
            await CaptureSplashAsync(host, home, source, output, language.LanguageID, token);
            var service = new TestMcpSettingsService();
            service.Clients.Add(new("codex", service.Settings.Port, true));
            service.Clients.Add(new("claude", service.Settings.Port + 1, false));
            var settings = new PreferencesWindow(host, mcpService: service);
            settings.Mcp.Discover = () => TestMcpSettingsService.Discover(host.DirectoryPath);
            settings.Show(home);
            await SaveAsync(settings, output, $"preferences-{language.LanguageID}", token);
            await CaptureThemeAsync(settings, home, output, language.LanguageID, token);
            await CapturePreferenceSearchAsync(settings, output, language.LanguageID, token);
            settings.Height = 720;
            await settings.Mcp.EnsureReadyAsync();
            settings.Mcp.Requirements = "# Canvas\n1920 × 1080";
            Assert.True(await settings.Mcp.FlushAsync());
            Assert.Equal(3, settings.Mcp.VisibleClients.Count());
            await SaveAsync(settings, output, $"mcp-{language.LanguageID}", token);
            settings.Close();
            var projectSettings = new ProjectSettingsWindow(() => source.Document);
            projectSettings.Show(home);
            await SaveAsync(projectSettings, output, $"project-settings-{language.LanguageID}", token);
            projectSettings.Pages.SelectedItem = projectSettings.ClipTab;
            await SaveAsync(projectSettings, output, $"project-clips-{language.LanguageID}", token);
            projectSettings.Pages.SelectedItem = projectSettings.PluginsTab;
            await SaveAsync(projectSettings, output, $"project-plugins-{language.LanguageID}", token);
            projectSettings.Pages.SelectedItem = projectSettings.Pages.Items.Cast<TabItem>()
                .Single(item => Equals(item.Header, "AssetImages"));
            await SaveAsync(projectSettings, output, $"project-images-{language.LanguageID}", token);
            projectSettings.Close();
            var preview = new AssetPackageWindow(new(review, true));
            preview.Show(home);
            await SaveAsync(preview, output, $"asset-package-{language.LanguageID}", token);
            preview.Close();
            var export = new AssetPackageWindow(new(AssetPackage.Browse(source, token), [source.Document.TimelineId]));
            export.Show(home);
            await SaveAsync(export, output, $"export-package-{language.LanguageID}", token);
            export.Close();
        }
        await home.StartAsync(first.Path);
        var a = Assert.Single(host.Sessions);
        var b = (await host.OpenAsync(a, second.Path, true)).Studio!;
        Assert.False(home.IsVisible);
        Assert.Equal(2, host.Sessions.Length);
        await host.Tasks.DrainAsync(token);
        await SaveAsync(b.Window, output, "second", token);
        var filter = EffectGraphs.Create(GraphKind.Filter, "Imported");
        AssetPackage.Export(first with { Document = first.Document with { Graphs = [filter] } }, [filter.Id],
            package, overwrite: true, token: token);
        var importing = b.ImportProjectFilesAsync([package], AssetFolders.Root);
        while (b.Window.OwnedWindows.Count == 0 && !importing.IsCompleted)
        {
            await Task.Delay(10, token);
        }
        if (importing.IsFaulted)
        {
            await importing;
        }
        var import = Assert.IsType<AssetPackageWindow>(Assert.Single(b.Window.OwnedWindows));
        import.Close(true);
        await importing;
        Assert.Equal(filter.Id, Assert.Single(ProjectStore.Open(second.Path).Document.Graphs).Id);
        a.Window.Close();
        Assert.Same(b, Assert.Single(host.Sessions));
        Assert.Null(startup.Welcome);
        await b.RequestCloseAsync();
        Assert.Empty(host.Sessions);
        await SaveAsync(startup.Welcome!, output, "return", token);
        Assert.True(await startup.RequestExitAsync());
        Assert.Null(startup.Welcome);
    }

    private static async Task CaptureThemeAsync(PreferencesWindow settings, Window home, string output, string language,
        CancellationToken token)
    {
        var view = settings.ThemeView;
        settings.Pages.SelectedItem = settings.ThemeTab;
        var appearance = settings.Categories.Items.OfType<TreeViewItem>()
            .Single(item => Equals(item.Header, UiLanguage.Get("Theme.Appearance")));
        var colors = Assert.Single(appearance.Items.OfType<TreeViewItem>());
        colors.IsExpanded = true;
        Assert.Equal(7, colors.Items.Count);
        await SaveAsync(settings, output, $"theme-dark-{language}", token);
        Assert.True(view.ModeSelector.IsEffectivelyVisible && view.ModeSelector.Bounds.Width > 0);
        view.ModeSelector.SelectedIndex = 1;
        await SaveAsync(settings, output, $"theme-light-{language}", token);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, home.ActualThemeVariant);
        var accent = Assert.IsType<TextBox>(view.SearchFields.Single(row => row.Key == "Theme.Color.Accent").Target);
        Assert.Equal("#006F62", accent.Text);
        accent.Text = "#7943A5";
        await SaveAsync(home, output, $"theme-preview-{language}", token);
        view.PaletteSelector.SelectedIndex = 0;
        await SaveAsync(settings, output, $"theme-edit-dark-{language}", token);
        Assert.True(view.PalettePreview.IsEffectivelyVisible);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Dark, view.PalettePreview.ActualThemeVariant);
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, home.ActualThemeVariant);
        view.PaletteSelector.SelectedIndex = 1;
        settings.Categories.SelectedItem = colors.Items.OfType<TreeViewItem>()
            .Single(item => Equals(item.Header, UiLanguage.Get("Theme.Group.Audio")));
        await SaveAsync(settings, output, $"theme-audio-{language}", token);
        view.ModeSelector.SelectedIndex = 0;
        Assert.Equal("#73D8C1", accent.Text);
        settings.Pages.SelectedItem = settings.ToolsTab;
        await SaveAsync(settings, output, $"preferences-tools-{language}", token);
        settings.Pages.SelectedItem = settings.WorkbenchTab;
        await SaveAsync(settings, output, $"preferences-workbench-{language}", token);
    }

    private static async Task CapturePreferenceSearchAsync(PreferencesWindow settings, string output, string language,
        CancellationToken token)
    {
        settings.Width = settings.MinWidth;
        settings.Height = settings.MinHeight;
        var model = Assert.IsType<PreferencesViewModel>(settings.DataContext);
        settings.SearchBox.Focus();
        settings.SearchBox.Text = UiLanguage.Get("Settings.CacheLimit");
        await SaveAsync(settings, output, $"preferences-results-{language}", token);
        Assert.True(settings.SearchResults.IsEffectivelyVisible);
        Assert.NotEmpty(model.Results);
        OpenFirst();
        await SaveAsync(settings, output, $"preferences-cache-{language}", token);
        Assert.Same(settings.RenderPipelineTab, settings.Pages.SelectedItem);
        Assert.False(model.Rendering.CustomCache);
        Assert.False(settings.GpuCacheSize.IsEffectivelyVisible);
        Assert.Contains("preference-match", settings.GpuCacheModeSelector.Classes);
        settings.GpuCacheModeSelector.SelectedIndex = 1;
        await SaveAsync(settings, output, $"preferences-custom-{language}", token);
        Assert.True(settings.GpuCacheSize.IsEffectivelyVisible);
        Assert.Contains("preference-match", settings.GpuCacheSize.Classes);
        Assert.Empty(model.SearchHint);

        settings.SearchBox.Focus();
        settings.SearchBox.Text = "nv-no-matching-preference";
        await SaveAsync(settings, output, $"preferences-empty-{language}", token);
        Assert.Empty(model.Results);
        Assert.DoesNotContain("preference-match", settings.GpuCacheSize.Classes);

        settings.SearchBox.Text = UiLanguage.Get("Settings.McpPort");
        settings.UpdateLayout();
        OpenFirst();
        await SaveAsync(settings, output, $"preferences-port-{language}", token);
        Assert.Same(settings.McpTab, settings.Pages.SelectedItem);
        Assert.Contains("preference-match", settings.McpView.PortInput.Classes);
        model.Search = "";
        settings.UpdateLayout();
        Assert.False(settings.SearchResults.IsEffectivelyVisible);
        Assert.DoesNotContain("preference-match", settings.McpView.PortInput.Classes);
        Assert.Same(settings.McpTab, settings.Pages.SelectedItem);

        void OpenFirst()
        {
            Assert.Equal(0, settings.SearchResults.SelectedIndex);
            settings.SearchBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
        }
    }

    private static async Task CaptureSplashAsync(StudioHost host, Window home, ProjectFile project, string output,
        string language, CancellationToken token)
    {
        using var progress = new ProjectSplashViewModel(host.Tasks, project.Path);
        var splash = new ProjectSplashWindow(progress);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = host.Tasks.Submit(new StudioTask("Tasks.PrepareProject", context =>
        {
            var files = AssetDatabase.DescribeAssets(project.Document);
            var index = files.Length / 2;
            context.ReportProgress(new("Tasks.ResolveReferences", index, files.Length, files[index].Path));
            return release.Task;
        }, canCancel: false, keepHistory: false));
        try
        {
            progress.Track(task);
            splash.Present(home);
            await SaveAsync(splash, output, $"splash-{language}", token);
        }
        finally
        {
            release.TrySetResult();
            splash.Close();
            await task.Completion;
        }
    }

    private static async Task SaveAsync(Window window, string directory, string file, CancellationToken token)
    {
        await Task.Delay(250, token);
        window.UpdateLayout();
        Assert.True(window.IsVisible);
        if (window is not ProjectSplashWindow)
        {
            WindowHeaderAssertions.Check(window);
        }
        using var bitmap = new RenderTargetBitmap(PixelSize.FromSize(window.Bounds.Size, 1), new(96, 96));
        bitmap.Render(window);
        bitmap.Save(Path.Combine(directory, file + ".png"), PngBitmapEncoderOptions.Default);
    }
}
