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

    internal ConsoleViewModel ConsoleModel => console.Model;

    private void InitializeConsole()
    {
        Window.SetPanel(WorkbenchPanel.Console, console);
        console.Locate += (item, target) => _ = RunAsync(() => LocateConsoleAsync(item, target));
        console.RefreshRequested += QueueInspection;
        Changed += QueueInspection;
        Persisted += QueueInspection;
        UiLanguage.Changed += QueueInspection;
        Opened += () =>
        {
            consoleSession++;
            console.Model.Reset();
        };
        consoleTimer.Tick += (_, _) =>
        {
            if (!consolePending.Reader.TryPeek(out _))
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
            if (batch.Count > 0)
            {
                console.Model.Append(batch);
            }
        };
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

    private void QueueInspection() => _ = RefreshDiagnosticsAsync();

    internal async Task RefreshDiagnosticsAsync()
    {
        inspection?.Cancel();
        if (File is not { } file)
        {
            return;
        }
        using var current = new CancellationTokenSource();
        inspection = current;
        var token = current.Token;
        var diagnostics = currentVersion?.Errors ?? [];
        try
        {
            await Task.Delay(120, token);
            var entries = await Task.Run(() => new ProjectDiagnostics(file).Inspect(diagnostics, token), token);
            if (!token.IsCancellationRequested)
            {
                console.Model.SetIssues(file.Document.TimelineId, entries);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!token.IsCancellationRequested)
            {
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

    private Action<ScriptLog> LogSink(string origin)
    {
        var session = consoleSession;
        return log =>
        {
            if (session != Volatile.Read(ref consoleSession))
            {
                return;
            }
            consolePending.Writer.TryWrite((session, new(log.Level, origin, log.Message, log.Path, log.ScriptId,
                log.TimelineId, log.GraphId, log.NodeId, EffectId: log.EffectId, Line: log.Line, Column: log.Column,
                Stack: log.StackTrace, Frame: log.FrameIndex, Time: DateTime.Now)));
        };
    }

    private void ReportFailure(string origin, Exception error, Guid timeline)
    {
        console.Model.Append([new("Error", origin, error.Message, TimelineId: timeline,
            Stack: error.StackTrace ?? "", Time: DateTime.Now)]);
    }

    internal async Task LocateConsoleAsync(ConsoleEntry entry, string target = "Default")
    {
        void Unavailable() => transport.Status = UiLanguage.Get("Console.Unavailable");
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
                return;
            }
            if (!Document.Assets.Any(a => a.Id == id) && !Document.Resources.Any(r => r.Id == id) &&
                !Document.Scripts.Any(s => s.Id == id))
            {
                Unavailable();
                return;
            }
            Window.ShowPanel(WorkbenchPanel.Assets);
            assets.SelectResource(id);
            if (Document.Resources.FirstOrDefault(r => r.Id == id) is { Missing: false, Extension: ".nvmat" or ".nvstyle" })
            {
                await ResourceCommandAsync("Open", id);
            }
            return;
        }
        if (entry.TimelineId is { } timeline)
        {
            if (!Document.Timelines.Any(t => t.Id == timeline))
            {
                Unavailable();
                return;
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
                if (entry.Frame is null && clip is not null)
                {
                    SequenceEditor.Seek(clip.Start);
                }
            }
            if (entry.Frame is { } frame)
            {
                Seek(frame * (double)Document.FrameRate.Denominator / Document.FrameRate.Numerator);
            }
            return;
        }
        if (target == "Graph" && entry.GraphId is { } graphId && Definition(graphId) is { } graph)
        {
            if (entry.NodeId is not { } expanded)
            {
                OpenGraphFile(graphId);
                return;
            }
            if (ProjectDiagnostics.FindNode(graph, Document.Graphs, expanded) is not { } found)
            {
                Unavailable();
                return;
            }
            NavigateGraph(graphId, found.Path, restoreSelection: false);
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
}
