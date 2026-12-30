using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private long projectRevision;

    private bool ToolBusy => exporting is not null || transport.Playing || player.IsPlaying || SourceMonitor.Playing;

    private async Task ChooseEditorToolAsync()
    {
        var tools = currentVersion?.Build.EditorTools.Values.OrderBy(t => t.MenuPath).ToArray() ?? [];
        if (tools.Length == 0)
        {
            await Choose(Window, UiLanguage.Get("EditorToolNew"), UiLanguage.Get("EditorToolEmpty"), UiLanguage.Get("Ok"));
            return;
        }
        var picker = new ComboBox
        {
            ItemsSource = tools.Select(tool => tool.MenuPath).ToArray(), SelectedIndex = 0,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var actions = Row();
        var dialog = Dialog(UiLanguage.Get("EditorToolNew"), Column(picker, actions));
        actions.Children.Add(Button(UiLanguage.Resource("Cancel"), dialog.Close));
        actions.Children.Add(Button(UiLanguage.Resource("EditorToolRun"), () => dialog.Close(true), true));
        if (await dialog.ShowDialog<bool>(Window) && picker.SelectedIndex >= 0)
        {
            await RunEditorToolAsync(tools[picker.SelectedIndex].ScriptId);
        }
    }

    internal async Task RunEditorToolAsync(Guid id)
    {
        void CheckReady()
        {
            if (ToolBusy)
            {
                throw new InvalidOperationException(UiLanguage.Get("EditorToolBusy"));
            }
            if (HasBlockingError || code.HasUnappliedChanges || pendingRefresh)
            {
                throw new InvalidOperationException(UiLanguage.Get("EditorToolFix"));
            }
        }

        CheckReady();
        if (File is not { } file || currentVersion?.Build is not { } build ||
            !build.EditorTools.TryGetValue(id, out var schema))
        {
            throw new InvalidOperationException(UiLanguage.Get("ScriptEditorToolMissing"));
        }
        if (!trust.IsTrusted)
        {
            await AllowCodeAsync();
            if (!trust.IsTrusted)
            {
                return;
            }
        }
        CheckReady();
        if (File != file || currentVersion?.Build.CacheKey != build.CacheKey)
        {
            throw new InvalidOperationException(UiLanguage.Get("ScriptEditorToolStale"));
        }
        var revision = projectRevision;
        var project = ProjectId;
        var generation = trust.Generation;
        var snapshot = EditorSnapshot.From(file.Document, revision);
        var selection = new EditorSelection(SequenceEditor.Selection.TrackId, [.. SequenceEditor.SelectedClips],
            Math.Max(0, SequenceEditor.Now))
        {
            AssetIds = [.. SelectedAssetIds], ActiveAssetId = ActiveAssetId, ActiveFolderId = ActiveFolderId
        };
        var log = LogSink("EditorTool", Guid.NewGuid(), build.CacheKey);
        var trusted = trust.IsTrusted;
        var proposal = await Operations.RunAsync("Tasks.EditorTool", context => Task.Run(async () =>
        {
            var token = context.CancellationToken;
            await using var worker = new ScriptWorkerClient();
            worker.SetProject(build);
            var result = await worker.PlanAsync(id, snapshot, selection, TimeSpan.FromSeconds(10), trusted, token, log,
                assets: ScriptAssetsSession.Create(file, token));
            token.ThrowIfCancellationRequested();
            if (!result.Success || result.Changes is not { } changes)
            {
                foreach (var issue in result.Diagnostics.Where(diagnostic => diagnostic.IsError))
                {
                    log(new("Error", issue.Message, issue.FilePath ?? schema.Path, issue.Line, issue.Column, "",
                        id, TimelineId: snapshot.TimelineId));
                }
                throw new InvalidDataException(result.Diagnostics.FirstOrDefault(diagnostic => diagnostic.IsError)?.Message
                    ?? UiLanguage.Get("ScriptEditorToolResult"));
            }
            if (!changes.IsValidFor(snapshot))
            {
                throw new InvalidDataException(UiLanguage.Get("ScriptEditorToolResult"));
            }
            var timeline = changes.AssetEdits.Length > 0 || changes.IsEmpty ? null :
                EditorToolPlan.Preview(file.Document, revision, changes);
            return (changes, timeline, result.EditorActions);
        }, context.CancellationToken), canCancel: true);

        void CheckCurrent()
        {
            CheckReady();
            if (Closing || project != ProjectId || generation != trust.Generation || !trust.IsTrusted ||
                File != file || projectRevision != revision || currentVersion?.Build.CacheKey != build.CacheKey)
            {
                throw new InvalidOperationException(UiLanguage.Get("ScriptEditorToolStale"));
            }
        }

        CheckCurrent();
        if (proposal.changes.AssetEdits.Length > 0)
        {
            if (await ReviewAssetChangesAsync(file, proposal.changes, schema.MenuPath, CheckCurrent))
            {
                await ApplyEditorActionsAsync(proposal.EditorActions);
            }
            return;
        }
        if (proposal.timeline is not { } plan)
        {
            await ApplyEditorActionsAsync(proposal.EditorActions);
            return;
        }
        await using var review = new EditorReviewViewModel(file, plan, schema.MenuPath, selection.Time, trusted, log);
        if (!await new EditorReviewWindow(review).ShowDialog<bool>(Window))
        {
            return;
        }
        CheckCurrent();
        var result = plan.Apply(Document, projectRevision);
        CommitPlannedEdit(result.TimelineId, result, "HistoryBatch");
        if (plan.Changes.AddClips.FirstOrDefault() is { } first)
        {
            SequenceEditor.Select(new TimelineSelection(first.TrackId, first.Clip.Id));
        }
        Window.ShowPanel(WorkbenchPanel.Timeline);
        await ApplyEditorActionsAsync(proposal.EditorActions);
    }
}
