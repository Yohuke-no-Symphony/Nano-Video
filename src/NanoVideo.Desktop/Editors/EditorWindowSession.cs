using System.Windows.Input;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Editors;

internal sealed class EditorWindowSession : ObservableObject, IDisposable
{
    private readonly Func<EditorWindowUpdate?> read;
    private readonly Func<EditorWindowUpdate, EditorWindowEvent, ScriptResult, Task> respond;
    private readonly LinkedList<EditorWindowEvent> pending = [];
    private readonly Dictionary<string, EditorWindowEvent> drafts = new(StringComparer.Ordinal);
    private readonly CancellationTokenSource lifetime = new();
    private (long Generation, VideoTime Time)? lastPosition;
    private ProjectResource[]? viewResources;
    private ProjectResource[] windowViews = [];
    private ScriptWorkerClient? worker;
    private ScriptWorkerClient? loading;
    private EditorSurface? surface;
    private string? state;
    private ProjectScripts? compiled;
    private ProjectResource[] compiledViews = [];
    private string? error;
    private bool busy;
    private bool failed;
    private bool fallback;
    private string? failedBuild;
    private ProjectResource[] failedViews = [];

    public EditorWindowSession(string id, Guid instanceId, Guid? assetId, Func<EditorWindowUpdate?> read,
        Func<EditorWindowUpdate, EditorWindowEvent, ScriptResult, Task> respond)
    {
        Id = id;
        InstanceId = instanceId;
        AssetId = assetId;
        this.read = read;
        this.respond = respond;
        Retry = new RelayCommand(() => Post(new("retry")));
    }

    public string Id { get; }
    public Guid InstanceId { get; }
    public Guid? AssetId { get; }
    internal string? LocalState { get; set; }
    public Control? Content => surface?.Root;
    public string? Error
    {
        get => error;
        private set
        {
            if (SetProperty(ref error, value))
            {
                OnPropertyChanged(nameof(HasError));
            }
        }
    }

    public bool HasError => Error is not null;
    public ICommand Retry { get; }
    internal bool IsDisposed => lifetime.IsCancellationRequested;
    internal event Action? Failed;
    internal long DrawCount { get; private set; }
    internal void Refresh() => Post(new("refresh"));

    internal void RefreshPosition(VideoTime time, long generation = 0)
    {
        // A script observes exact time, including moves within one preview frame.
        if (lastPosition != (generation, time))
        {
            lastPosition = (generation, time);
            Refresh();
        }
    }

    internal void Invalidate()
    {
        lastPosition = null;
        viewResources = null;
        // Pending input belongs to the previous selection and must never be replayed against a new target.
        // An already queued cancellation must still reach the worker if selection changes twice in one dispatch.
        var cancellations = pending.Where(input => input.Kind == "cancel").ToArray();
        pending.Clear();
        drafts.Clear();
        foreach (var cancellation in cancellations)
        {
            pending.AddLast(cancellation);
        }
        surface?.CancelCapture();
        Refresh();
    }

    internal void Post(EditorWindowEvent input)
    {
        if (IsDisposed)
        {
            return;
        }
        if (input.Kind is "change" or "preview")
        {
            drafts[input.Target] = input;
        }
        if (input.Kind is "drag" or "move" or "preview" or "refresh" && pending.Last is { } previous &&
            previous.Value.Kind == input.Kind && previous.Value.Target == input.Target)
        {
            previous.Value = input;
            return;
        }
        pending.AddLast(input);
        if (!busy)
        {
            busy = true;
            Dispatcher.UIThread.Post(Pump);
        }
    }

    private async void Pump()
    {
        try
        {
            while (!IsDisposed && pending.First is { } item)
            {
                pending.RemoveFirst();
                if (ReferenceEquals(drafts.GetValueOrDefault(item.Value.Target), item.Value))
                {
                    drafts.Remove(item.Value.Target);
                }
                var update = read();
                if (update is null)
                {
                    continue;
                }
                if (!ReferenceEquals(viewResources, update.Resources))
                {
                    windowViews = update.Resources.Where(resource => resource.Extension == ".axaml").ToArray();
                    viewResources = update.Resources;
                }
                var views = windowViews;
                var unchangedFailure = failed && item.Value.Kind != "retry" && failedBuild == update.Build.CacheKey &&
                    failedViews.SequenceEqual(views);
                if (unchangedFailure && !fallback)
                {
                    continue;
                }
                try
                {
                    await Draw(update, item.Value, views, unchangedFailure);
                }
                catch (Exception exception)
                {
                    if (!IsDisposed && update.IsCurrent())
                    {
                        // A broken replacement has not touched the live worker. Keep it interactive, but never
                        // continue with a worker that itself threw, timed out or failed validation.
                        fallback = !unchangedFailure && worker is not null &&
                            (loading is not null || !update.Build.Success || !update.Build.Windows.ContainsKey(Id));
                        failed = true;
                        failedBuild = update.Build.CacheKey;
                        failedViews = views;
                        Error = exception.Message;
                        if (Content is { } view)
                        {
                            view.IsEnabled = fallback;
                        }
                        Failed?.Invoke();
                    }
                }
                finally
                {
                    if (loading is { } rejected)
                    {
                        loading = null;
                        _ = rejected.DisposeAsync();
                    }
                }
            }
        }
        catch (Exception exception)
        {
            Error = exception.Message;
        }
        finally
        {
            busy = false;
        }
    }

    private async Task Draw(EditorWindowUpdate update, EditorWindowEvent input, ProjectResource[] views, bool usePrevious)
    {
        var build = usePrevious ? compiled! : update.Build;
        if (usePrevious)
        {
            views = compiledViews;
        }
        if (!build.Success || !build.Windows.TryGetValue(Id, out var schema))
        {
            throw new InvalidDataException(build.Success ? $"{Id} · {UiLanguage.Get("EditorWindowInvalid")}" : build.Message);
        }
        var replace = !usePrevious && (worker is null || compiled?.CacheKey != build.CacheKey ||
            failed || !surface!.MatchesViews(views));
        if (replace)
        {
            loading = new();
            loading.SetProject(build);
            input = new("open");
        }
        var source = loading ?? worker!;
        var assets = update.Reader is null ? null : await update.Reader;
        if (IsDisposed || !update.IsCurrent())
        {
            return;
        }
        var result = await source.DrawWindowAsync(new(Id, InstanceId, input, AssetId, state, LocalState), update.Snapshot,
            update.Selection, TimeSpan.FromSeconds(5), true, lifetime.Token, update.Log, assets);
        if (IsDisposed || !update.IsCurrent())
        {
            return;
        }
        if (!result.Success || result.Window is not { } frame)
        {
            throw new InvalidDataException(result.Diagnostics.FirstOrDefault()?.Message ?? UiLanguage.Get("ScriptWorkerInvalidResponse"));
        }
        if (replace || !surface!.Matches(views, frame.Widgets))
        {
            var candidate = new EditorSurface(views, schema, frame.Widgets, Post);
            try
            {
                candidate.Present(frame.Widgets, assets, drafts);
                candidate.Root.Measure(new(800, 600));
            }
            catch
            {
                candidate.Dispose();
                throw;
            }
            surface?.Dispose();
            surface = candidate;
            OnPropertyChanged(nameof(Content));
        }
        else
        {
            surface.Present(frame.Widgets, assets, drafts);
        }
        if (replace)
        {
            var old = worker;
            worker = loading;
            loading = null;
            compiled = build;
            compiledViews = views;
            if (old is not null)
            {
                _ = old.DisposeAsync();
            }
        }
        if (!usePrevious)
        {
            failed = fallback = false;
            failedViews = [];
            Error = null;
        }
        state = frame.State;
        LocalState = frame.LocalState;
        DrawCount++;
        await respond(update, input, result);
        if (frame.Repaint && !IsDisposed)
        {
            Dispatcher.UIThread.Post(Refresh, DispatcherPriority.Background);
        }
    }

    public void Dispose()
    {
        if (IsDisposed)
        {
            return;
        }
        lifetime.Cancel();
        Failed = null;
        surface?.Dispose();
        pending.Clear();
        drafts.Clear();
        if (worker is not null)
        {
            _ = worker.DisposeAsync();
            worker = null;
        }
        if (loading is not null)
        {
            _ = loading.DisposeAsync();
            loading = null;
        }
    }
}
