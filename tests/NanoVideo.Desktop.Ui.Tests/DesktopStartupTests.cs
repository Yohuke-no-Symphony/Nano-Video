using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class DesktopStartupTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("NanoVideo-startup-");
    private readonly List<Window> windows = [];
    private int quits;

    private DesktopStartupCoordinator Startup(StudioHost host) => new(host, windows.Add, () => quits++);

    private ProjectFile Project(string name) =>
        ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault(name));

    [AvaloniaFact]
    public async Task QueuedSplashAllowsDraggingAndCancellingWithoutOpeningTheProject()
    {
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { MaximumConcurrentTasks = 1 });
        var startup = Startup(host);
        await startup.StartAsync(null);
        var home = startup.Welcome!;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = host.Tasks.Submit(new StudioTask("Tasks.Preview", _ => release.Task));
        try
        {
            var project = Project("Demo");
            var opening = home.StartAsync(project.Path);
            await Dispatcher.Yield();
            var splash = Assert.Single(home.OwnedWindows.OfType<ProjectSplashWindow>());
            Assert.True(splash.IsVisible);
            Assert.Empty(host.Sessions);
            Assert.Equal("Demo", splash.Model.ProjectName);
            Assert.Equal(UiLanguage.Get("Tasks.Queued"), splash.Model.Stage);
            Assert.True(splash.Model.CanCancel);
            splash.UpdateLayout();
            var bar = Assert.Single(splash.GetVisualDescendants().OfType<ProgressBar>());
            Assert.True(bar.IsIndeterminate);

            var handled = false;
            splash.AddHandler(InputElement.PointerPressedEvent, (_, e) => handled = e.Handled,
                RoutingStrategies.Bubble, handledEventsToo: true);
            Point Center(Visual visual) => visual.TranslatePoint(new Rect(visual.Bounds.Size).Center, splash)!.Value;
            var title = Assert.Single(splash.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == splash.Model.ProjectName);
            var artwork = Assert.Single(splash.GetVisualDescendants().OfType<Image>());
            var margin = new Point(4, splash.Bounds.Height - 4);
            splash.MouseDown(margin, MouseButton.Right);
            splash.MouseUp(margin, MouseButton.Right);
            Assert.False(handled);
            foreach (var point in new[] { new Point(30, 40), Center(artwork), Center(title), Center(bar), margin })
            {
                handled = false;
                splash.MouseDown(point, MouseButton.Left);
                splash.MouseUp(point, MouseButton.Left);
                Assert.True(handled, $"Missing move area at {point}");
                Assert.False(opening.IsCompleted);
            }

            var cancel = Assert.Single(splash.GetVisualDescendants().OfType<Button>());
            var buttonCenter = Center(cancel);
            splash.MouseDown(buttonCenter, MouseButton.Left);
            splash.MouseUp(buttonCenter, MouseButton.Left);
            await opening.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            Assert.False(splash.IsVisible);
            Assert.Empty(home.OwnedWindows);
            Assert.True(Assert.IsType<WelcomeViewModel>(home.DataContext).Available);
            Assert.Empty(host.Settings.Recent);
            Assert.Empty(host.Sessions);
        }
        finally
        {
            release.TrySetResult();
            await blocker.Completion;
            home.Close();
        }
    }

    [AvaloniaFact]
    public async Task ReplacingAProjectRestoresTheSplashAfterTheUnsavedPromptAndKeepsTheWindow()
    {
        var host = new StudioHost(root.FullName);
        var startup = Startup(host);
        await startup.StartAsync(Project("First").Path);
        var session = Assert.Single(host.Sessions);
        var next = Project("Second");
        session.Edit(session.Document with { Name = "Draft" });
        var opening = host.OpenAsync(session, next.Path, false);
        var splash = Assert.Single(session.Window.OwnedWindows.OfType<ProjectSplashWindow>());
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!opening.IsCompleted && !session.Window.OwnedWindows.Any(w => w is not ProjectSplashWindow))
        {
            await Task.Delay(10, timeout.Token);
        }
        Assert.False(splash.IsVisible);
        var prompt = Assert.Single(session.Window.OwnedWindows, w => w.IsVisible);
        prompt.Close(2);
        var result = await opening.WaitAsync(timeout.Token);
        Assert.True(result.Success, result.Error);
        Assert.Same(session, Assert.Single(host.Sessions));
        Assert.Equal(next.Path, session.File!.Path);
        Assert.Empty(session.Window.OwnedWindows);
        Assert.True(await startup.RequestExitAsync());
    }

    [AvaloniaFact]
    public async Task TimelineOpenReportsBothScansAndReferencesThenReleasesSplash()
    {
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = true });
        var startup = Startup(host);
        var project = Project("Timeline");
        await startup.StartAsync(null);
        var home = startup.Welcome!;
        var path = project.Document.Timelines.Single().Path;
        var reported = new System.Collections.Concurrent.ConcurrentBag<StudioTaskProgress>();
        host.Tasks.Changed += (_, _) =>
        {
            foreach (var task in host.Tasks.GetSnapshots().Where(item => !item.IsFinished && item.Progress.Total > 0))
            {
                reported.Add(task.Progress);
            }
        };
        var opening = home.StartAsync(Path.Combine(project.DirectoryPath, path));
        var splash = Assert.Single(home.OwnedWindows.OfType<ProjectSplashWindow>());
        await opening;
        Assert.False(splash.IsVisible);
        Assert.Equal(project.Path, Assert.Single(host.Sessions).File!.Path);
        foreach (var stage in new[] { "Tasks.ReadProject", "Tasks.IndexAssets", "Tasks.ResolveReferences" })
        {
            Assert.Contains(reported, item => item.Stage == stage && item.Detail == path && item.Fraction is >= 0 and < 1);
        }
        Assert.True(await startup.RequestExitAsync());
    }

    [AvaloniaFact]
    public async Task StartupShowsWelcomeWithoutWorkbenchAndCancelledNewKeepsSelection()
    {
        var host = new StudioHost(root.FullName);
        var project = Project("Project");
        host.Configure(host.Settings.Opened(project));
        var startup = Startup(host);
        await startup.StartAsync(null);
        var home = Assert.IsType<WelcomeWindow>(Assert.Single(windows));
        var model = Assert.IsType<WelcomeViewModel>(home.DataContext);
        Assert.False(model.CanReturn);
        Assert.Empty(host.Sessions);
        var opening = home.StartAsync(create: true);
        await home.StartAsync(project.Path);
        Assert.True(model.Busy);
        var setup = Assert.IsType<NewProjectDialog>(Assert.Single(home.OwnedWindows));
        setup.Close();
        await opening;
        Assert.False(model.Busy);
        Assert.Same(home, startup.Welcome);
        Assert.Equal(project.Path, model.Selected?.Path);
        home.Close();
        Assert.Equal(1, quits);
    }

    [AvaloniaFact]
    public async Task InvalidStartupAndNewWindowDoNotExposeAnEmptyEditor()
    {
        var host = new StudioHost(root.FullName);
        var startup = Startup(host);
        var broken = Project("broken");
        File.WriteAllText(broken.Path, "{");
        await startup.StartAsync(broken.Path);
        var home = Assert.IsType<WelcomeWindow>(Assert.Single(windows));
        Assert.True(Assert.IsType<WelcomeViewModel>(home.DataContext).HasError);
        await home.StartAsync(Project("Valid").Path);
        var session = Assert.Single(host.Sessions);
        Assert.False(home.IsVisible);
        Assert.Null(startup.Welcome);
        var id = session.ProjectId;
        session.Edit(session.Document with { Name = "Unsaved" });
        var next = await host.OpenAsync(session, broken.Path, true);
        Assert.Equal(ProjectOpenStatus.Failed, next.Status);
        Assert.Same(session, Assert.Single(host.Sessions));
        Assert.Equal(id, session.ProjectId);
        Assert.True(session.Modified);
        Assert.Equal("Unsaved", session.Document.Name);
        Assert.Equal("Valid", Assert.Single(host.Settings.Recent).Name);
        Assert.True(await session.RequestCloseAsync(UnsavedPolicy.Discard));
        Assert.True(startup.Welcome!.IsVisible);
        startup.Welcome.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CancelMissingMediaLeavesProjectAndHistoryUntouched(bool refresh)
    {
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { AutoRefreshAssets = refresh });
        var project = Project("Offline");
        var image = Path.Combine(root.FullName, "image.png");
        var linked = Path.Combine(root.FullName, "external.png");
        File.WriteAllBytes(image, [1, 2, 3]);
        File.WriteAllBytes(linked, [4, 5, 6]);
        var file = ProjectStore.Persist(AssetCatalog.Import(AssetCatalog.Import(project, image), linked));
        var local = file.Document.Assets[0];
        File.Delete(AssetCatalog.Resolve(file, local));
        File.Delete(AssetCatalog.Resolve(file, file.Document.Assets[1]));
        var extra = Path.Combine(file.DirectoryPath, "Assets", "another.png");
        File.WriteAllBytes(extra, [7, 8, 9]);
        var before = Directory.GetFiles(file.DirectoryPath, "*", SearchOption.AllDirectories).Order().ToArray();
        var startup = Startup(host);
        await startup.StartAsync(null);
        var home = startup.Welcome!;
        var opening = home.StartAsync(file.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        while (!home.OwnedWindows.Any(window => window is not ProjectSplashWindow) && !opening.IsCompleted)
        {
            await Task.Delay(15, timeout.Token);
        }
        var prompt = Assert.Single(home.OwnedWindows, window => window.IsVisible);
        var paths = prompt.GetVisualDescendants().OfType<ListBox>().Single();
        Assert.Equal(2, paths.ItemCount);
        prompt.Close();
        await opening;
        Assert.Same(home, startup.Welcome);
        Assert.Empty(host.Sessions);
        Assert.Empty(host.Settings.Recent);
        Assert.Equal(before, Directory.GetFiles(file.DirectoryPath, "*", SearchOption.AllDirectories).Order());
        var continued = await host.OpenAsync(null, file.Path, false, new(Unsaved: UnsavedPolicy.Cancel, OpenWithoutMedia: true));
        Assert.True(continued.Success, continued.Error);
        Assert.Contains(continued.Studio!.Document.Assets, a => a.Id == local.Id);
        Assert.Equal(refresh, File.Exists(extra + ".meta"));
        Assert.True(await startup.RequestExitAsync());
        Assert.Null(startup.Welcome);
    }

    [AvaloniaFact]
    public async Task MenuAndTitleCloseOnlyReturnToWelcomeAfterLastWindow()
    {
        var host = new StudioHost(root.FullName);
        var startup = Startup(host);
        var first = Project("A");
        await startup.StartAsync(first.Path);
        var a = Assert.Single(host.Sessions);
        Assert.Equal(WorkbenchCommandCatalog.Actions.Select(x => (x.Id, x.Default)),
            a.Window.Commands.Select(x => (x.Id, x.Default)));
        var b = (await host.OpenAsync(a, Project("B").Path, true)).Studio!;
        Assert.Equal(2, host.Sessions.Length);
        var existing = await host.OpenAsync(b, first.Path, true);
        Assert.Equal(ProjectOpenStatus.Activated, existing.Status);
        Assert.Same(a, existing.Studio);
        var command = Assert.IsAssignableFrom<IAsyncRelayCommand>(a.Window.Commands.Single(c => c.Id == "CloseProject").Command);
        await command.ExecuteAsync(null);
        Assert.Same(b, Assert.Single(host.Sessions));
        Assert.Null(startup.Welcome);
        await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        // Activation can schedule another inspection after DrainAsync captures the active tasks.
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        b.Window.Closed += (_, _) => closed.TrySetResult();
        b.Window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Empty(host.Sessions);
        Assert.Same(startup.Welcome, Assert.Single(windows.OfType<WelcomeWindow>()));
        Assert.Equal(0, quits);
        startup.Welcome!.Close();
        Assert.Equal(1, quits);
    }

    [AvaloniaFact]
    public async Task CancellingCloseKeepsRunningEdit()
    {
        var host = new StudioHost(root.FullName);
        var startup = Startup(host);
        await startup.StartAsync(Project("Busy").Path);
        var studio = Assert.Single(host.Sessions);
        studio.Edit(studio.Document with { Name = "Changed" });
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var job = studio.Operations.RunAsync("Tasks.ImportMedia", context =>
        {
            started.SetResult();
            return release.Task.WaitAsync(context.CancellationToken);
        }, canCancel: true);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            var closing = studio.RequestCloseAsync();
            var prompt = Assert.Single(studio.Window.OwnedWindows);
            prompt.Close();
            Assert.False(await closing);
            Assert.False(studio.Closing);
            Assert.True(studio.Modified);
            Assert.Contains(host.Tasks.GetSnapshots(), item => item.Name == "Tasks.ImportMedia" &&
                item.State == StudioTaskState.Running && item.ScopeId == studio.Operations.Id);
            release.SetResult();
            await job;
            Assert.True(await studio.RequestCloseAsync(UnsavedPolicy.Save));
            Assert.Equal("Changed", ProjectStore.Open(studio.File!.Path).Document.Name);
        }
        finally
        {
            release.TrySetResult();
            startup.Welcome?.Close();
        }
    }

    [AvaloniaFact]
    public async Task ConcurrentClosesShowWelcomeOnceAndExplicitExitDoesNotReopenIt()
    {
        var host = new StudioHost(root.FullName);
        var startup = Startup(host);
        var path = Project("One").Path;
        await startup.StartAsync(path);
        await host.OpenAsync(null, Project("Two").Path, true);
        var closing = host.Sessions.Select(s => s.RequestCloseAsync()).ToArray();
        Assert.All(await Task.WhenAll(closing), Assert.True);
        Assert.Single(windows.OfType<WelcomeWindow>());
        await startup.Welcome!.StartAsync(path);
        Assert.True(await startup.RequestExitAsync());
        Assert.Equal(1, quits);
        Assert.Single(windows.OfType<WelcomeWindow>());
        Assert.Empty(host.Sessions);
    }

    [AvaloniaFact]
    public async Task ExitDuringOpenRejectsLateSuccess()
    {
        var host = new StudioHost(root.FullName);
        host.Configure(host.Settings with { MaximumConcurrentTasks = 1 });
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = host.Tasks.Submit(new StudioTask("Tasks.Preview", _ => release.Task));
        var startup = Startup(host);
        var opening = startup.StartAsync(Project("Late").Path);
        Assert.True(host.Opening);
        Assert.True(await startup.RequestExitAsync());
        release.SetResult();
        await blocker.Completion;
        await opening;
        Assert.Empty(windows);
        Assert.Empty(host.Sessions);
        Assert.Empty(host.Settings.Recent);
        Assert.Equal(1, quits);
    }

    public void Dispose()
    {
        foreach (var window in windows.Distinct().Where(w => w.IsVisible).ToArray())
        {
            window.Close();
        }
        root.Delete(true);
    }
}
