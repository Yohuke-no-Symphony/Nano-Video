using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.ViewModels;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class TaskCenterTests : IDisposable
{
    private readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("nv-tasks-");

    [AvaloniaFact]
    public void TaskViewsNeverInheritTheWorkbenchModelBeforeControllerAttachment()
    {
        var window = App.CreateMainWindow();
        try
        {
            Assert.IsType<MainWindowViewModel>(window.DataContext);
            Assert.Null(window.TaskCenter.DataContext);
            Assert.Null(window.AssetProgress.DataContext);
            Assert.False(window.AssetProgress.IsVisible);

            _ = new StudioController(window, new StudioHost(folder.FullName));
            var center = Assert.IsType<TaskCenterViewModel>(window.TaskCenter.DataContext);
            Assert.Same(center, window.AssetProgress.DataContext);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task HistoryRowsCenterLabelsWithAndWithoutProjectNames()
    {
        var host = new StudioHost(folder.FullName);
        var window = host.Create();
        try
        {
            window.Show();
            await host.Tasks.Submit(new StudioTask("Tasks.OpenProject", _ => Task.CompletedTask)).Completion;
            await host.Tasks.Submit(new StudioTask("Tasks.Preview", _ => Task.CompletedTask,
                "Midnight Symphony · MidnightDance")).Completion;
            window.TaskCenter.ShowTasks();
            Render(window);
            var popup = Assert.IsType<Flyout>(window.TaskCenter.TasksButton.Flyout);
            var content = Assert.IsType<Grid>(popup.Content);
            var labels = content.GetVisualDescendants().OfType<TextBlock>()
                .Where(text => text.IsEffectivelyVisible && text.DataContext is TaskRowViewModel &&
                    !string.IsNullOrEmpty(text.Text)).ToArray();
            Assert.Equal(5, labels.Length);
            foreach (var label in labels)
            {
                var card = label.GetVisualAncestors().OfType<Border>().First();
                var center = label.TranslatePoint(new Rect(label.Bounds.Size).Center, card)!.Value;
                Assert.InRange(Math.Abs(center.Y - card.Bounds.Height / 2), 0, 0.5);
            }
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task QueuedSaveGuardsOnlyItsWindowAndPersistsTheLimitAndProject()
    {
        var host = new StudioHost(folder.FullName);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        var other = host.Create();
        var preferences = new PreferencesViewModel(host.Settings, window.Commands) { ConcurrentTasks = 1 };
        host.Configure(preferences.Build(host.Settings));
        Assert.Equal(1, new StudioHost(folder.FullName).Tasks.MaximumConcurrentTasks);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            window.Show();
            other.Show();
            var original = Create("Original", 2);
            studio.Attach(original);
            studio.Edit(studio.Document with { Name = "Updated" });
            await host.Tasks.DrainAsync(timeout.Token);
            var blocking = host.Tasks.Submit(new StudioTask("VideoExport", _ => release.Task));
            var save = Assert.IsAssignableFrom<IAsyncRelayCommand>(window.Commands.Single(c => c.Id == "Save").Command);
            var saving = save.ExecuteAsync(null);
            Render(window);
            var center = Assert.IsType<TaskCenterViewModel>(window.TaskCenter.DataContext);
            var queued = Assert.Single(center.CurrentTasks, row => row.Id != blocking.Id);
            Assert.Equal(UiLanguage.Get("Tasks.Queued"), queued.Stage);
            Assert.Equal("Original", ProjectStore.Open(original.Path).Document.Name);
            Assert.False(window.Commands.Single(c => c.Id == "Undo").Command.CanExecute(null));
            Assert.All(window.Workbench.Tools, tool => Assert.False(tool.Body.IsEnabled));
            Assert.True(window.TaskCenter.IsEffectivelyEnabled);
            Assert.All(other.Workbench.Tools, tool => Assert.True(tool.Body.IsEnabled));
            Assert.True(other.Commands.Single(c => c.Id == "Undo").Command.CanExecute(null));
            release.SetResult();
            await saving.WaitAsync(timeout.Token);
            Render(window);
            Assert.Equal("Updated", ProjectStore.Open(original.Path).Document.Name);
            Assert.False(studio.Operations.IsEditingRestricted);
            Assert.All(window.Workbench.Tools, tool => Assert.True(tool.Body.IsEnabled));
            Assert.True(window.Commands.Single(c => c.Id == "Undo").Command.CanExecute(null));
            Assert.Contains(host.Tasks.GetSnapshots(), item => item.Name == "Tasks.SaveProject" &&
                item.ScopeId == studio.Operations.Id && item.State == StudioTaskState.Succeeded);
        }
        finally
        {
            release.TrySetResult();
            await host.Tasks.DrainAsync(timeout.Token);
            other.Close();
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OpeningWithOneSlotReleasesItBeforeStartingPreview()
    {
        var host = new StudioHost(folder.FullName);
        host.Configure(host.Settings with { MaximumConcurrentTasks = 1 });
        var file = Create("Opening", 2);
        var window = host.Create(file.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            window.Show();
            while (!host.Tasks.GetSnapshots().Any(item => item.Name == "Tasks.Preview" && item.IsFinished))
            {
                await Task.Delay(10, timeout.Token);
            }
            Render(window);
            Assert.Equal(file.Document.Name, Assert.IsType<MainWindowViewModel>(window.DataContext).Project.Name);
            var tasks = host.Tasks.GetSnapshots();
            var open = Assert.Single(tasks, item => item.Name == "Tasks.OpenProject");
            var preview = Assert.Single(tasks, item => item.Name == "Tasks.Preview");
            Assert.Equal(StudioTaskState.Succeeded, open.State);
            Assert.Equal(StudioTaskState.Succeeded, preview.State);
            Assert.NotNull(open.ScopeId);
            Assert.Equal(open.ScopeId, preview.ScopeId);
            Assert.False(host.Tasks.IsEditingRestricted(open.ScopeId.Value));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FlyoutTracksSharedProgressLanguageCancellationAndHistory()
    {
        var original = UiLanguage.Current;
        var host = new StudioHost(folder.FullName);
        var window = host.Create();
        var second = host.Create();
        var center = Assert.IsType<TaskCenterViewModel>(window.TaskCenter.DataContext);
        var other = Assert.IsType<TaskCenterViewModel>(second.TaskCenter.DataContext);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var started = new TaskCompletionSource<MediaTaskProgress>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            window.Width = window.MinWidth;
            window.Show();
            second.Show();
            var operation = host.Tasks.Submit(new StudioTask("Tasks.Preview", async context =>
            {
                var progress = new MediaTaskProgress(context);
                progress.Report(new SpectrumProgress(SpectrumStage.Decoding));
                started.SetResult(progress);
                await release.Task;
                context.CancellationToken.ThrowIfCancellationRequested();
            }, "保存"));
            var reporter = await started.Task;
            var row = Assert.Single(center.CurrentTasks);
            Assert.True(row.IsIndeterminate);
            Assert.Equal(operation.Id, Assert.Single(other.CurrentTasks).Id);
            var button = window.TaskCenter.FindControl<Button>("TasksButton")!;
            Render(window);
            var flyout = Assert.IsType<Flyout>(button.Flyout);
            Assert.Equal(PlacementMode.TopEdgeAlignedRight, flyout.Placement);
            var content = Assert.IsType<Grid>(flyout.Content);
            Click(window, button);
            Render(window);
            Assert.True(flyout.IsOpen);
            var bar = Assert.Single(content.GetVisualDescendants().OfType<ProgressBar>());
            Assert.True(bar.IsIndeterminate);
            await Task.Run(() => reporter.Report(new SpectrumProgress(SpectrumStage.Transforming, 98, 100)),
                TestContext.Current.CancellationToken);
            foreach (var pack in UiLanguage.Packs)
            {
                UiLanguage.Use(pack.LanguageID);
                Render(window);
                Assert.Same(row, Assert.Single(center.CurrentTasks));
                Assert.False(bar.IsIndeterminate);
                Assert.Equal(.98, bar.Value);
                var texts = content.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text).ToArray();
                Assert.Contains(pack.Strings["Tasks.Title"], texts);
                Assert.Contains(pack.Strings["Tasks.Current"], texts);
                Assert.Contains(UiLanguage.Get("ComputingSpectrum"), texts);
                Assert.Contains("98%", texts);
                Assert.Contains("保存", texts);
                Assert.Equal(UiLanguage.Format("Tasks.Button", 1), AutomationProperties.GetName(button));
                Assert.Same(window.CanvasSize.Parent, window.TaskCenter.Parent);
                var bounds = window.TaskCenter.Bounds;
                Assert.True(bounds.Width > 0 && bounds.Height > 0);
                Assert.True(window.ProjectName.Bounds.Right < bounds.Left);
                Assert.True(bounds.Right < window.CanvasSize.Bounds.Left);
                // The 25 DIP button and an even-height label can differ by half a pixel after layout rounding.
                Assert.InRange(Math.Abs(window.CanvasSize.Bounds.Center.Y - bounds.Center.Y), 0, 0.5);
            }

            var cancel = content.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "TaskCancelButton");
            Assert.True(cancel.IsEffectivelyVisible);
            cancel.Command!.Execute(null);
            Render(window);
            Assert.False(cancel.IsVisible);
            Assert.Equal(UiLanguage.Get("Tasks.Cancelling"), Assert.Single(other.CurrentTasks).Stage);
            Assert.False(operation.Completion.IsCompleted);
            release.SetResult();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation.Completion);
            Render(window);
            Assert.Empty(center.CurrentTasks);
            Assert.Equal(UiLanguage.Get("Tasks.Cancelled"), Assert.Single(center.RecentTasks).Stage);
            var failed = host.Tasks.Submit(new StudioTask("VideoExport", _ => Task.FromException(new IOException("bad file"))));
            await Assert.ThrowsAsync<IOException>(() => failed.Completion);
            Render(window);
            Assert.Contains(content.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "bad file");
            var clear = content.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ClearHistoryButton");
            clear.Command!.Execute(null);
            Assert.True(center.IsEmpty);
            Assert.True(other.IsEmpty);
            Assert.False(center.ClearHistoryCommand.CanExecute(null));
            flyout.Hide();
        }
        finally
        {
            release.TrySetResult();
            second.Close();
            window.Close();
            UiLanguage.Use(original);
        }
    }

    [AvaloniaFact]
    public void PreviewProgressNeverInheritsThePlaybackContext()
    {
        var model = new PlaybackViewModel();
        // Checking only after the window opens would miss transient inheritance during construction.
        var contexts = new List<object?>();
        using var subscription = StyledElement.DataContextProperty.Changed.AddClassHandler<TaskProgressView>(
            (view, _) => contexts.Add(view.DataContext));
        var preview = new PreviewPanel(model, new());
        var progress = Assert.Single(preview.GetLogicalDescendants().OfType<TaskProgressView>());
        Assert.DoesNotContain(model, contexts);
        Assert.Null(progress.DataContext);
        Assert.False(progress.IsVisible);
    }

    [AvaloniaFact]
    public async Task PreviewCancellationOffersRetryAndReplacementDiscardsObsoleteLoad()
    {
        var host = new StudioHost(folder.FullName);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        var preview = Assert.IsType<PreviewPanel>(window.Workbench.Tools.Single(t => t.Panel == WorkbenchPanel.Preview).Body.Content);
        var model = Assert.IsType<PlaybackViewModel>(preview.DataContext);
        var first = Create("First", 2);
        var next = Create("Next", 5);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            window.Show();
            Render(window);
            studio.Attach(first);
            var row = Assert.IsType<TaskRowViewModel>(model.PreviewTask);
            var progress = Assert.Single(preview.GetVisualDescendants().OfType<TaskProgressView>());
            Assert.Same(row, progress.DataContext);
            Assert.True(progress.IsVisible);
            Assert.Equal(row.Stage, progress.FindControl<TextBlock>("StageText")!.Text);
            row.CancelCommand.Execute(null);
            await host.Tasks.DrainAsync(timeout.Token);
            Render(window);
            Assert.Null(progress.DataContext);
            Assert.False(progress.IsVisible);
            Assert.False(model.CanPlay);
            Assert.True(model.CanRetryPreview);
            Assert.Equal(UiLanguage.Get("Tasks.Cancelled"), model.EmptyPreview);
            var retry = preview.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RetryPreview");
            Assert.True(retry.IsEffectivelyVisible);
            Click(window, retry);
            Assert.False(model.CanRetryPreview);
            await host.Tasks.DrainAsync(timeout.Token);
            Assert.True(model.CanPlay);
            Assert.Equal(2, model.Range.Duration);

            studio.Attach(first);
            studio.Attach(next);
            await host.Tasks.DrainAsync(timeout.Token);
            Render(window);
            Assert.Equal(5, model.Range.Duration);
            Assert.True(model.CanPlay);
            Assert.False(model.CanRetryPreview);
            Assert.Null(model.PreviewTask);
            Assert.Empty(model.EmptyPreview);
            Assert.Contains(host.Tasks.GetSnapshots(), task => task.State == StudioTaskState.Cancelled);
        }
        finally
        {
            window.Close();
            await host.Tasks.DrainAsync(timeout.Token);
        }
    }

    [AvaloniaFact]
    public async Task ClosingCancelsPendingEditsAndWaitsForTheirCleanup()
    {
        var host = new StudioHost(folder.FullName);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        var cleanup = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        window.Show();
        var job = studio.Operations.RunAsync("Tasks.ImportMedia", async context =>
        {
            try
            {
                await Task.Delay(Timeout.Infinite, context.CancellationToken);
            }
            finally
            {
                await cleanup.Task;
            }
        }, canCancel: true);
        try
        {
            window.Close();
            Assert.Equal(StudioTaskState.Cancelling, Assert.Single(host.Tasks.GetSnapshots()).State);
            Assert.True(window.IsVisible);
            cleanup.SetResult();
            await closed.Task.WaitAsync(timeout.Token);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job);
            Assert.False(studio.Operations.IsEditingRestricted);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                studio.Operations.RunAsync("Tasks.SaveProject", _ => Task.CompletedTask));
        }
        finally
        {
            cleanup.TrySetResult();
            host.Tasks.CancelScope(studio.Operations.Id);
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    }

    [AvaloniaFact]
    public async Task ChangedDestinationDuringFreezeIsRejectedBeforeStartingTheWorker()
    {
        var host = new StudioHost(folder.FullName);
        host.Tasks.MaximumConcurrentTasks = 1;
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        var file = Create("Export", .5);
        var destination = Path.Combine(folder.FullName, "movie.mp4");
        File.WriteAllText(destination, "approved");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = host.Tasks.Submit(new StudioTask("Busy", _ => release.Task));
        try
        {
            window.Show();
            var export = studio.ExportSnapshotAsync(file, destination, true);
            Assert.Contains(host.Tasks.GetSnapshots(), task => task.Name == "Tasks.FreezeOutput" && task.State == StudioTaskState.Queued);
            File.WriteAllText(destination, "a newer cut");
            release.SetResult();
            await Assert.ThrowsAsync<IOException>(() => export);
            Assert.DoesNotContain(host.Tasks.GetSnapshots(), task => task.Name == "VideoExport");
            Assert.Equal("a newer cut", File.ReadAllText(destination));
            Assert.Empty(Directory.GetDirectories(Path.Combine(file.DirectoryPath, "versions", "queue")));
        }
        finally
        {
            release.TrySetResult();
            await blocker.Completion;
            window.Close();
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        }
    }

    [AvaloniaFact]
    public async Task ClosingExportOwnerWaitsForWorkerAndDoesNotCancelOtherWindows()
    {
        var host = new StudioHost(folder.FullName);
        var window = App.CreateMainWindow();
        var studio = new StudioController(window, host);
        var file = Create("Export", 10);
        var destination = Path.Combine(folder.FullName, "movie.mp4");
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var other = host.Tasks.Submit(new StudioTask("Tasks.Preview", _ => release.Task, "Other"));
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        try
        {
            window.Show();
            Render(window);
            var export = studio.ExportSnapshotAsync(file, destination, false);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            while (!host.Tasks.GetSnapshots().Any(task => task.Name == "VideoExport"))
            {
                if (export.IsCompleted)
                {
                    await export;
                    Assert.Fail("No video export task was submitted.");
                }
                await Task.Delay(5, timeout.Token);
            }
            var popup = Assert.IsType<Flyout>(window.TaskCenter.FindControl<Button>("TasksButton")!.Flyout);
            Assert.True(popup.IsOpen);
            popup.Hide();
            Assert.Contains(host.Tasks.GetSnapshots(), task => task.Name == "VideoExport" && task.CanCancel);
            window.Close();
            await closed.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.Empty(folder.GetDirectories(".nanovideo-*"));
            Assert.False(File.Exists(destination));
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => export);
            Assert.Equal(StudioTaskState.Running, other.Snapshot.State);
            Assert.Contains(host.Tasks.GetSnapshots(), task => task.Name == "VideoExport" && task.State == StudioTaskState.Cancelled);
        }
        finally
        {
            release.SetResult();
            if (window.IsVisible)
            {
                window.Close();
            }
            await host.Tasks.DrainAsync(TestContext.Current.CancellationToken);
        }
    }

    private ProjectFile Create(string name, double duration)
    {
        var clip = new Clip(Guid.NewGuid(), name, ClipKind.Shape, 0, duration) { Shape = new() };
        var track = new Track(Guid.NewGuid(), name, TrackKind.Standard) { Clips = [clip] };
        var project = ProjectDocument.CreateDefault(name) with { Sequence = new() { Tracks = [track] } };
        return ProjectCreationService.Create(folder.FullName, project);
    }

    private static void Click(Window window, Button button)
    {
        var point = button.TranslatePoint(new Rect(button.Bounds.Size).Center, window)!.Value;
        window.MouseDown(point, MouseButton.Left);
        window.MouseUp(point, MouseButton.Left);
    }

    private static void Render(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        using var frame = window.CaptureRenderedFrame();
    }

    public void Dispose() => folder.Delete(true);
}
