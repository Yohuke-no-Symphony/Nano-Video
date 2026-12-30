using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.ScriptProjects;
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
        try
        {
            var plan = await scope.RunAsync("Tasks.OpenProject", context =>
                Task.Run(() => ProjectOpenPlan.Read(path), context.CancellationToken), canCancel: true,
                resource: path, cancellationToken: options.Token);
            Check();
            identity = StudioTaskScope.FileResource(plan.File.Path);
            var timeline = path.EndsWith(".nvtimeline", StringComparison.OrdinalIgnoreCase)
                ? plan.File.Document.TimelineId : (Guid?)null;
            while (attaching.TryGetValue(identity, out var existing))
            {
                await existing.Task.WaitAsync(options.Token);
                Check();
            }
            attaching.Add(identity, new(TaskCreationOptions.RunContinuationsAsynchronously));
            reserved = true;
            if (await ActivateExistingAsync(plan.File.Path, timeline, options) is { } opened)
            {
                return opened;
            }

            if (plan.Missing.Length > 0 && !(options.ReviewMissing?.Invoke(plan) ?? options.OpenWithoutMedia))
            {
                if (!options.Interactive)
                {
                    return new(ProjectOpenStatus.MissingMedia, Missing: plan.Missing, Path: plan.File.Path);
                }
                var owner = options.Owner ?? WelcomeOwner?.Invoke();
                if (owner is null || !await ConfirmOfflineAsync(owner, plan))
                {
                    return new(ProjectOpenStatus.Cancelled);
                }
                Check();
            }

            if (current?.File is not null)
            {
                replacing = await current.PrepareCloseAsync(options.Unsaved, options.Owner);
                if (!replacing || !await current.FinishClosePreparationAsync())
                {
                    return new(ProjectOpenStatus.Cancelled);
                }
                Check();
            }

            Check();
            options.EnterCommit?.Invoke();
            var refresh = Settings.AutoRefreshAssets;
            var (file, build) = await scope.RunAsync("Tasks.RefreshAssets", context => Task.Run(() =>
            {
                var loaded = plan.Complete(refresh);
                ScriptVersion? compiled = null;
                if (ScriptVersion.RequiresCompilation(loaded.Document))
                {
                    context.ReportProgress(new("Tasks.CompileScripts"));
                    compiled = ScriptVersion.Compile(loaded.Document.Scripts, context.CancellationToken, loaded.Document.Resources, loaded.Document.Graphs);
                }
                return (loaded, compiled);
            }), resource: plan.File.Path);
            Check();
            if (replacing && !current!.CanFinishClose)
            {
                return new(ProjectOpenStatus.Cancelled);
            }
            candidate = current ?? new StudioController(App.CreateMainWindow(), this, scope);
            candidate.Attach(file, build);
            if (current is null)
            {
                candidate.Window.Show();
            }
            committed = true;
            if (replacing)
            {
                current!.CancelClose();
                replacing = false;
            }
            return await CompleteOpenAsync(candidate, options.Interactive);
        }
        finally
        {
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
                candidate?.Window.Close();
                scope.Close();
                await scope.DrainAsync();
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

    private async Task<ProjectOpenResult?> ActivateExistingAsync(string path, Guid? timeline, ProjectOpenOptions options)
    {
        var key = StudioTaskScope.FileResource(path);
        var existing = Sessions.FirstOrDefault(item => StudioTaskScope.FileResource(item.File!.Path) == key);
        if (existing is null)
        {
            return null;
        }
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
        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }
        window.Activate();
    }

    private static Task<bool> ConfirmOfflineAsync(Window owner, ProjectOpenPlan plan)
    {
        var paths = new ListBox
        {
            ItemsSource = plan.Missing.Select(a => StudioUi.Label(AssetCatalog.Resolve(plan.File, a))).ToArray(),
            MaxHeight = 260
        };
        var actions = StudioUi.Row();
        var dialog = StudioUi.Dialog(UiLanguage.Get("MissingProjectMedia"),
            StudioUi.Column(StudioUi.Label(UiLanguage.Get("MissingProjectMediaHint")), paths, actions), 570);
        actions.Children.Add(StudioUi.Button(UiLanguage.Get("OpenAnyway"), () => dialog.Close(true), true));
        actions.Children.Add(StudioUi.Button(UiLanguage.Get("Cancel"), () => dialog.Close(false)));
        return dialog.ShowDialog<bool>(owner);
    }
}
