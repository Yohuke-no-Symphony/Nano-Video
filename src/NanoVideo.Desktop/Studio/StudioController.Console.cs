using System.Threading.Channels;
using Avalonia;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Diagnostics;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly ConsoleView console = new();
    private readonly Channel<(int Session, ConsoleEntry Entry)> consolePending =
        Channel.CreateBounded<(int Session, ConsoleEntry Entry)>(new BoundedChannelOptions(ConsoleViewModel.HISTORY_CAPACITY)
        {
            SingleReader = true, FullMode = BoundedChannelFullMode.DropOldest
        });
    private readonly DispatcherTimer consoleTimer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private CancellationTokenSource? inspection;
    private int consoleSession;
    private readonly Stack<ConsoleBookmark> consoleBookmarks = [];

    internal ConsoleViewModel ConsoleModel => console.Model;

    private void LogEditorMessage(string level, string origin, string message, Guid? assetId = null,
        Guid? timelineId = null, string? path = null, string? stack = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            FlushConsole(new(level, origin, message, path, assetId == Guid.Empty ? null : assetId,
                timelineId == Guid.Empty ? null : timelineId, Stack: stack ?? "",
                Time: DateTime.Now, ProjectName: Document.Name));
        }
    }

    private Action<string, string> ResourceLog(ProjectResource resource)
    {
        var project = ProjectId;
        return (level, message) =>
        {
            if (project == ProjectId && !closing)
            {
                var current = Document.Resources.FirstOrDefault(item => item.Id == resource.Id);
                LogEditorMessage(level, "Asset", message, resource.Id, path: current?.Path ?? resource.Path);
            }
        };
    }

    private void InitializeConsole()
    {
        Window.SetPanel(WorkbenchPanel.Console, console);
        Window.ConsoleStatus.DataContext = console.Model;
        Window.ConsoleStatus.Click += (_, _) =>
        {
            Window.ShowPanel(WorkbenchPanel.Console);
            console.Model.SelectLatest();
        };
        console.Locate += (item, target) => _ = RunAsync(() => LocateConsoleAsync(item, target));
        console.RefreshRequested += QueueInspection;
        console.ReturnRequested += () => _ = RunAsync(ReturnFromConsoleAsync);
        Changed += QueueInspection;
        Persisted += QueueInspection;
        UiLanguage.Changed += QueueInspection;
        Opened += () =>
        {
            consoleSession++;
            consoleBookmarks.Clear();
            console.Model.Reset();
            Window.ConnectLayoutLog(error => LogEditorMessage("Error", "EditorTool", error.Message, stack: error.StackTrace));
        };
        consoleTimer.Tick += (_, _) => FlushConsole();
        consoleTimer.Start();
        Window.Closed += (_, _) =>
        {
            consoleSession++;
            consoleTimer.Stop();
            UiLanguage.Changed -= QueueInspection;
            inspection?.Cancel();
            consolePending.Writer.TryComplete();
        };
    }

    internal void FlushConsole(ConsoleEntry? finalEntry = null)
    {
        if (finalEntry is null && !consolePending.Reader.TryPeek(out _))
        {
            return;
        }
        var batch = new List<ConsoleEntry>();
        while (batch.Count < ConsoleViewModel.HISTORY_CAPACITY && consolePending.Reader.TryRead(out var item))
        {
            if (item.Session == consoleSession)
            {
                batch.Add(item.Entry);
            }
        }
        // Keep buffered script output ahead of the operation's failure in the same UI update.
        if (finalEntry is not null)
        {
            batch.Add(finalEntry);
        }
        if (batch.Count > 0)
        {
            console.Model.Append(batch);
        }
    }

    private void QueueInspection() => _ = RefreshDiagnosticsAsync();

    internal async Task RefreshDiagnosticsAsync()
    {
        if (compiling is not null)
        {
            await compilation;
        }
        inspection?.Cancel();
        if (File is not { } file)
        {
            return;
        }
        using var current = new CancellationTokenSource();
        inspection = current;
        var token = current.Token;
        var diagnostics = currentVersion is { } version
            ? version.Errors.Concat(version.EditorBuild.Diagnostics).Distinct().ToArray() : [];
        try
        {
            await Task.Delay(120, token);
            var entries = await Task.Run(() => new ProjectDiagnostics(file).Inspect(diagnostics, token), token);
            if (!token.IsCancellationRequested)
            {
                FlushConsole();
                console.Model.SetIssues(file.Document.TimelineId, [.. entries, .. VariantIssues(file.Document)]);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested)
            {
                FlushConsole();
                console.Model.SetIssues(file.Document.TimelineId, [new("Error", "Asset", error.Message)]);
            }
        }
        finally
        {
            if (inspection == current)
            {
                inspection = null;
            }
        }
    }

    private Action<ScriptLog> LogSink(string origin, Guid? taskId = null, string? compilation = null)
    {
        var session = consoleSession;
        var project = Document.Name;
        var fallback = origin == "Preview" && KeepRunningVersion;
        compilation ??= (fallback ? workingVersion : currentVersion)?.Build.CacheKey;
        return log =>
        {
            if (session != Volatile.Read(ref consoleSession))
            {
                return;
            }
            consolePending.Writer.TryWrite((session, new(log.Level, origin, log.Message, log.Path, log.ScriptId,
                log.TimelineId, log.GraphId, log.NodeId, EffectId: log.EffectId, Line: log.Line, Column: log.Column,
                Stack: log.StackTrace, Frame: log.FrameIndex, Time: DateTime.Now,
                ComponentId: log.ComponentId, ObjectId: log.ObjectId, InstancePath: log.InstancePath,
                Compilation: log.Compilation ?? compilation, Fallback: fallback, ProjectName: project, TaskId: taskId,
                WorkerProcessId: log.WorkerProcessId)));
        };
    }

    private void ReportFailure(string origin, Exception error, Guid timeline)
    {
        FlushConsole(new("Error", origin, error.Message, TimelineId: timeline,
            Stack: error.StackTrace ?? "", Time: DateTime.Now));
    }

    internal async Task LocateConsoleAsync(ConsoleEntry entry, string target = "Default")
    {
        if (target == "Default" && entry.AssetId is null && entry.GraphId is null && entry.TimelineId is null &&
            entry.TrackId is null && entry.EffectId is null && entry.Frame is null)
        {
            return;
        }
        if (target == "Default" && entry.Origin == "Composition" && entry.TimelineId is { } variant)
        {
            if (entry.Level == "Info")
            {
                await RecoverVariantAsync(variant);
            }
            else
            {
                await ReviewVariantAsync(variant);
            }
            return;
        }
        var bookmark = new ConsoleBookmark(Document.TimelineId, SequenceEditor.Selection, [.. SequenceEditor.SelectedClips],
            transport.Position, SequenceEditor.FilterId);
        void Remember()
        {
            consoleBookmarks.Push(bookmark);
            console.Model.CanReturn = true;
        }
        void Unavailable() => LogEditorMessage("Warning", "EditorTool", UiLanguage.Get("Console.Unavailable"));
        if (target == "Default")
        {
            target = entry.AssetId.HasValue && (entry.Line > 0 || !entry.TimelineId.HasValue) ? "Asset" :
                entry.GraphId.HasValue ? "Graph" : "Timeline";
        }
        if (target == "Asset" && entry.AssetId is { } id)
        {
            if (EditableScript(id) is { Missing: false })
            {
                await OpenCodeAsync(id, entry.Line, entry.Column);
                Remember();
                return;
            }
            if (!Document.Assets.Any(a => a.Id == id) && !Document.Resources.Any(r => r.Id == id) &&
                !Document.Scripts.Any(s => s.Id == id))
            {
                Unavailable();
                return;
            }
            Window.ShowPanel(WorkbenchPanel.Assets);
            Remember();
            assets.SelectResource(id);
            if (Document.Resources.FirstOrDefault(r => r.Id == id) is { Missing: false, Extension: ".nvmat" or ".nvstyle" })
            {
                await ResourceCommandAsync("Open", id);
            }
            return;
        }
        if (entry.TimelineId is { } timeline)
        {
            if (Document.Timelines.FirstOrDefault(t => t.Id == timeline) is not { } destination)
            {
                Unavailable();
                return;
            }
            if (target == "Timeline" && entry.ComponentId is { } component)
            {
                var sequence = timeline == Document.TimelineId ? Document.Sequence : destination.Sequence;
                var owner = sequence.Tracks.FirstOrDefault(t =>
                    t.Id == entry.ObjectId && t.Components.Any(c => c.Id == component) ||
                    t.Clips.Any(clip => clip.Id == entry.ObjectId && clip.Components.Any(c => c.Id == component)));
                if (owner is null)
                {
                    Unavailable();
                    return;
                }
                entry = entry with { TrackId = owner.Id, ClipId = entry.ObjectId == owner.Id ? null : entry.ObjectId };
            }
            await SwitchTimelineAsync(timeline);
            if (Document.TimelineId != timeline)
            {
                return;
            }
        }
        if (target == "Timeline")
        {
            Window.ShowPanel(WorkbenchPanel.Timeline);
            if (entry.EffectId.HasValue || entry.TrackId.HasValue)
            {
                var track = Document.Sequence.Tracks.FirstOrDefault(t => entry.TrackId.HasValue
                    ? t.Id == entry.TrackId : TimelineProperties.Instances(t).Any(e => e.Id == entry.EffectId));
                if (track is null)
                {
                    Unavailable();
                    return;
                }
                var transition = track.Transitions.FirstOrDefault(t => t.Effect.Id == entry.EffectId);
                var clip = track.Clips.FirstOrDefault(c => entry.ClipId.HasValue ? c.Id == entry.ClipId :
                    entry.EffectId is { } effect && (c.Generator?.Id == effect || c.Effects.Any(e => e.Id == effect)));
                var selection = new TimelineSelection(track.Id, entry.ClipId ?? clip?.Id ?? transition?.RightId,
                    entry.EffectId, entry.TransitionId ?? transition?.Id);
                if (!SequenceEditor.HasSelection(selection))
                {
                    Unavailable();
                    return;
                }
                if (SequenceEditor.FilterId is { } filter && filter != track.Id)
                {
                    SequenceEditor.Filter(filter);
                }
                foreach (var parent in Document.Sequence.Hierarchy(track).Where(t => SequenceEditor.GroupClosed(t.Id)))
                {
                    SequenceEditor.ToggleExpanded(parent.Id);
                }
                SequenceEditor.Select(selection);
                if (entry.ComponentId is { } componentId)
                {
                    ShowComponent(componentId);
                }
                if (entry.Frame is null && clip is not null)
                {
                    SequenceEditor.Seek(clip.Start);
                }
            }
            if (entry.Frame is { } frame)
            {
                Seek(frame * (double)Document.FrameRate.Denominator / Document.FrameRate.Numerator);
            }
            Remember();
            return;
        }
        if (target == "Graph" && entry.GraphId is { } graphId && Definition(graphId) is { } graph)
        {
            if (entry.NodeId is not { } expanded)
            {
                OpenGraphFile(graphId);
                Remember();
                return;
            }
            if (ProjectDiagnostics.FindNode(graph, Document.Graphs, expanded) is not { } found)
            {
                Unavailable();
                return;
            }
            NavigateGraph(graphId, found.Path, restoreSelection: false);
            Remember();
            editor.SelectNode(found.Node);
            var canvas = editor.Canvas;
            if (canvas.Scene.Cards.FirstOrDefault(card => card.Ids.Contains(found.Node)) is { } card)
            {
                void Center()
                {
                    if (editor.SelectedIds.Contains(found.Node) && canvas.Bounds.Width > 0 && canvas.Bounds.Height > 0)
                    {
                        var zoom = Math.Clamp(canvas.Zoom, .75, 1.25);
                        canvas.Viewport = (zoom, new Rect(canvas.Bounds.Size).Center - card.Bounds.Center * zoom);
                    }
                }
                Center();
                Dispatcher.UIThread.Post(Center, DispatcherPriority.Loaded);
            }
            return;
        }
        Unavailable();
    }

    internal async Task ReturnFromConsoleAsync()
    {
        if (!consoleBookmarks.TryPeek(out var target))
        {
            return;
        }
        if (Document.Timelines.Any(t => t.Id == target.Timeline))
        {
            await SwitchTimelineAsync(target.Timeline);
            if (Document.TimelineId != target.Timeline)
            {
                return;
            }
            var selection = target.Selection;
            if (selection == default || SequenceEditor.HasSelection(selection))
            {
                if (SequenceEditor.FilterId is { } current && current != target.Filter)
                {
                    SequenceEditor.Filter(current);
                }
                if (target.Filter is { } filter && filter != SequenceEditor.FilterId &&
                    Document.Sequence.Tracks.Any(t => t.Id == filter))
                {
                    SequenceEditor.Filter(filter);
                }
                SequenceEditor.Select(default);
                foreach (var track in Document.Sequence.Tracks)
                {
                    foreach (var clip in track.Clips.Where(c => c.Id != selection.ClipId && target.Clips.Contains(c.Id)))
                    {
                        SequenceEditor.Select(new(track.Id, clip.Id), extend: true);
                    }
                }
                SequenceEditor.Select(selection, extend: true);
                Seek(target.Position);
                Window.ShowPanel(WorkbenchPanel.Timeline);
            }
            else
            {
                LogEditorMessage("Warning", "EditorTool", UiLanguage.Get("Console.Unavailable"));
            }
        }
        else
        {
            LogEditorMessage("Warning", "EditorTool", UiLanguage.Get("Console.Unavailable"));
        }
        consoleBookmarks.Pop();
        console.Model.CanReturn = consoleBookmarks.Count > 0;
    }
}
