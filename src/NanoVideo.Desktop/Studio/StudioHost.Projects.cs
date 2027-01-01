using Avalonia.Controls;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Startup;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioHost
{
    private readonly Dictionary<string, Task<ProjectOpenResult>> openings = [];
    private readonly Dictionary<string, TaskCompletionSource> attaching = [];
    internal Func<Window>? WelcomeOwner { get; set; }

    public async Task<ProjectOpenResult> OpenAsync(StudioController? current, string path, bool newWindow,
        ProjectOpenOptions? options = null)
    {
        options ??= new(current?.Window);
        if (newWindow)
        {
            current = null;
        }
        var absolute = Path.GetFullPath(path);
        var key = StudioTaskScope.FileResource(absolute);
        if (openings.TryGetValue(key, out var opening))
        {
            // A second command must not inherit another caller's discard or offline policy.
            if (!options.Interactive)
            {
                return new(ProjectOpenStatus.Cancelled);
            }
            return await opening.WaitAsync(options.Token);
        }
        var completion = new TaskCompletionSource<ProjectOpenResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        openings.Add(key, completion.Task);
        try
        {
            ProjectOpenResult result;
            try
            {
                result = await PrepareOpenAsync(current, absolute, options);
            }
            catch (OperationCanceledException)
            {
                result = new(ProjectOpenStatus.Cancelled);
            }
            catch (System.Text.Json.JsonException error)
            {
                result = new(ProjectOpenStatus.Failed, Error: UiLanguage.Get("OpenInvalidJson"), Detail: error.Message);
            }
            catch (Exception error)
            {
                result = new(ProjectOpenStatus.Failed, Error: error.Message, Failure: error);
            }
            completion.SetResult(result);
            return result;
        }
        finally
        {
            openings.Remove(key);
            NavigationChanged?.Invoke();
        }
    }

    private async Task<ProjectOpenResult> PrepareOpenAsync(StudioController? current, string path, ProjectOpenOptions options)
    {
        var session = current?.ProjectId;
        var revision = current?.Revision;
        void Check()
        {
            options.Token.ThrowIfCancellationRequested();
            if (Exiting || current is not null &&
                (!sessions.Contains(current) || current.ProjectId != session || current.Revision != revision))
            {
                throw new OperationCanceledException();
            }
            options.Check?.Invoke();
        }

        Check();
        if (await ActivateExistingAsync(path, null, options) is { } active)
        {
            return active;
        }

        StudioController? candidate = null;
        var scope = current?.Operations ?? new StudioTaskScope(Tasks,
            () => candidate?.Document.Name ?? Path.GetFileNameWithoutExtension(path), () => candidate?.File?.Path);
        string? identity = null;
        var reserved = false;
        var replacing = false;
        var committed = false;
        using var progress = options.Interactive ? new ProjectSplashViewModel(Tasks, path) : null;
        ProjectSplashWindow? splash = null;
        try
        {
            var reading = scope.RunAsync("Tasks.OpenProject", context =>
                Task.Run(() => ProjectOpenPlan.Read(path, context.CancellationToken,
                    (item, total, relative) => context.ReportProgress(new("Tasks.ReadProject", item - 1, total, relative))),
                    context.CancellationToken), canCancel: true,
                resource: path, cancellationToken: options.Token, submitted: task => progress?.Track(task));
            if (progress is not null)
            {
                splash = new(progress);
                splash.Present(options.Owner);
            }
            var plan = await reading;
            Check();
            progress?.SetStage("Tasks.PrepareProject", plan.File.Document.Name);
            identity = StudioTaskScope.FileResource(plan.File.Path);
            var timeline = path.EndsWith(".nvtimeline", StringComparison.OrdinalIgnoreCase)
                ? plan.File.Document.TimelineId : (Guid?)null;
            while (attaching.TryGetValue(identity, out var existing))
            {
                progress?.SetStage("Tasks.Queued", plan.File.Document.Name);
                await existing.Task.WaitAsync(options.Token);
                Check();
            }
            attaching.Add(identity, new(TaskCreationOptions.RunContinuationsAsynchronously));
            reserved = true;
            if (await ActivateExistingAsync(plan.File.Path, timeline, options, splash) is { } opened)
            {
                return opened;
            }

            if (plan.Missing.Length > 0 && !(options.ReviewMissing?.Invoke(plan) ?? options.OpenWithoutMedia))
            {
                if (!options.Interactive)
                {
                    return new(ProjectOpenStatus.MissingMedia, Missing: plan.Missing, Path: plan.File.Path);
                }
                splash?.Hide();
                var owner = options.Owner ?? WelcomeOwner?.Invoke();
                if (owner is null || !await ConfirmOfflineAsync(owner, plan))
                {
                    return new(ProjectOpenStatus.Cancelled);
                }
                Check();
            }

            if (current?.File is not null)
            {
                splash?.Hide();
                replacing = await current.PrepareCloseAsync(options.Unsaved, options.Owner);
                if (!replacing || !await current.FinishClosePreparationAsync())
                {
                    return new(ProjectOpenStatus.Cancelled);
                }
                Check();
            }

            Check();
            options.EnterCommit?.Invoke();
            splash?.Present(options.Owner);
            var refresh = Settings.AutoRefreshAssets;
            var attachment = await scope.RunAsync("Tasks.PrepareProject", context =>
                Task.Run(() => ProjectAttachment.Prepare(plan, refresh, context)),
                resource: plan.File.Path, submitted: task => progress?.Track(task));
            if (progress is not null)
            {
                progress.SetStage("Tasks.BuildWorkbench", attachment.File.Document.Name);
                await Dispatcher.Yield();
            }
            Check();
            if (replacing && !current!.CanFinishClose)
            {
                return new(ProjectOpenStatus.Cancelled);
            }
            candidate = current ?? new StudioController(App.CreateMainWindow(), this, scope);
            if (current is null && splash is not null)
            {
                await Dispatcher.Yield();
                Check();
            }
            candidate.AttachPrepared(attachment);
            if (current is null)
            {
                candidate.Window.Show();
            }
            committed = true;
            splash?.Close();
            splash = null;
            if (replacing)
            {
                current!.CancelClose();
                replacing = false;
            }
            return await CompleteOpenAsync(candidate, options.Interactive);
        }
        finally
        {
            splash?.Close();
            if (replacing)
            {
                current!.CancelClose();
            }
            if (reserved)
            {
                attaching.Remove(identity!, out var done);
                done!.TrySetResult();
            }
            if (current is null && !committed)
            {
                if (candidate is not null)
                {
                    await candidate.CommitCloseAsync();
                }
                else
                {
                    scope.Close();
                    await scope.DrainAsync();
                }
            }
        }
    }

    internal async Task<ProjectOpenResult> CompleteOpenAsync(StudioController studio, bool interactive)
    {
        var warnings = new List<string>();
        try
        {
            Configure(Settings.Opened(studio.File!));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            warnings.Add(error.Message);
        }
        if (interactive)
        {
            try
            {
                await studio.RequestProjectTrustAsync();
            }
            catch (Exception error)
            {
                warnings.Add(error.Message);
            }
        }
        var warning = warnings.Count == 0 ? null : UiLanguage.Format("ProjectOpenedWithWarning", string.Join("\n", warnings));
        if (interactive && warning is not null)
        {
            await StudioUi.Choose(studio.Window, UiLanguage.Get("ActionFailed"), warning, UiLanguage.Get("Ok"));
        }
        return new(ProjectOpenStatus.Opened, studio, warning, Path: studio.File!.Path);
    }

    private async Task<ProjectOpenResult?> ActivateExistingAsync(string path, Guid? timeline, ProjectOpenOptions options,
        ProjectSplashWindow? splash = null)
    {
        var key = StudioTaskScope.FileResource(path);
        var existing = Sessions.FirstOrDefault(item => StudioTaskScope.FileResource(item.File!.Path) == key);
        if (existing is null)
        {
            return null;
        }
        splash?.Hide();
        if (existing.Closing || timeline.HasValue &&
            !await existing.SwitchTimelineAsync(timeline.Value, options.Interactive))
        {
            return new(ProjectOpenStatus.Cancelled, existing);
        }
        Activate(existing.Window);
        return new(ProjectOpenStatus.Activated, existing, Path: existing.File!.Path);
    }

    internal static void Activate(Window window)
    {
        if (window.WindowState == Avalonia.Controls.WindowState.Minimized)
        {
            window.WindowState = Avalonia.Controls.WindowState.Normal;
        }
        window.Activate();
    }

    private static Task<bool> ConfirmOfflineAsync(Window owner, ProjectOpenPlan plan)
    {
        var body = new ReviewView(UiLanguage.Resource("MissingProjectMediaHint"));
        body.Paths.ItemsSource = plan.Missing.Select(item => AssetCatalog.Resolve(plan.File, item)).ToArray();
        body.Paths.IsVisible = true;
        var actions = body.Actions;
        var dialog = StudioUi.Dialog(UiLanguage.Get("MissingProjectMedia"), body, 570);
        actions.Children.Add(StudioUi.Button(UiLanguage.Get("OpenAnyway"), () => dialog.Close(true), true));
        actions.Children.Add(StudioUi.Button(UiLanguage.Get("Cancel"), () => dialog.Close(false)));
        return dialog.ShowDialog<bool>(owner);
    }
}
