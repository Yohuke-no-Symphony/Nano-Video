using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private StudioEditService? edits;
    internal StudioEditService Edits => edits ??= new(this);

    private ProjectHistory? HistoryFor(Guid timelineId, bool create)
    {
        if (timelineId == Document.TimelineId)
        {
            return history;
        }
        if (!Document.Timelines.Any(item => item.Id == timelineId))
        {
            throw new InvalidOperationException(UiLanguage.Get("MissingTimeline"));
        }
        var view = timelineViews.GetValueOrDefault(timelineId);
        if (view.History is null && create)
        {
            view.History = new();
            timelineViews[timelineId] = view;
        }
        return view.History;
    }

    internal EditCheckpoint? HistoryCheckpoint(Guid? timelineId, bool undo)
    {
        if (timelineId is not { } id)
        {
            return (undo ? projectUndo : projectRedo).TryPeek(out var entry) ? new(entry.Id, entry.Action) : null;
        }
        var stack = HistoryFor(id, false);
        return stack?.Available(ProjectEditPlan.Select(Document, id), undo) is { } edit ? new(edit.Id, edit.Action) : null;
    }

    internal Guid CommitPlannedEdit(Guid? timelineId, ProjectDocument result, string action)
    {
        var previous = Document;
        if (timelineId is not { } id)
        {
            var writesResources = result.Resources != previous.Resources && File is not null;
            if (writesResources)
            {
                using var writes = ProjectWritePlan.PrepareResources(File! with { Document = result });
                result = writes.Commit().Document;
            }
            RecordProject(previous, result, action);
            Apply(result, reusePreview: true);
            if (writesResources)
            {
                RememberAssetState();
            }
            return projectUndo.Peek().Id;
        }
        var original = ProjectEditPlan.Select(previous, id);
        var restored = ProjectEditPlan.Select(result, previous.TimelineId);
        var next = File is { } file ? ProjectWritePlan.ImportFonts(file with { Document = restored }, previous) : restored;
        var stack = HistoryFor(id, true)!;
        if (id == previous.TimelineId)
        {
            RecordTimeline(original, action);
        }
        else
        {
            stack.Rebase(original);
            stack.Record(original, action);
            historyNeedsRebase = true;
        }
        Apply(next, reusePreview: true);
        if (next != restored)
        {
            historyNeedsRebase = true;
            RememberAssetState();
        }
        return stack.EditId(true)!.Value;
    }

    internal void RestoreTimelineEdit(Guid timelineId, bool undo, Guid expectedId)
    {
        var current = Document;
        var target = ProjectEditPlan.Select(current, timelineId);
        var stack = HistoryFor(timelineId, false);
        if (stack is null || stack.Available(target, undo)?.Id != expectedId)
        {
            throw new InvalidOperationException(UiLanguage.Get("EditHistoryChanged"));
        }
        stack.Rebase(target);
        if (stack.EditId(undo) != expectedId)
        {
            throw new InvalidOperationException(UiLanguage.Get("EditHistoryChanged"));
        }
        var restored = undo ? stack.Undo(target) : stack.Redo(target);
        ProjectDocument result;
        try
        {
            CompositionGraph.Validate(restored);
            result = ProjectEditPlan.Select(restored, current.TimelineId);
        }
        catch
        {
            _ = undo ? stack.Redo(restored) : stack.Undo(restored);
            throw;
        }
        historyNeedsRebase = timelineId != current.TimelineId;
        Apply(result, reusePreview: true);
    }

    internal Task RestoreProjectEditAsync(bool undo, Guid expectedId)
    {
        if (HistoryCheckpoint(null, undo)?.Id != expectedId || HasDraft)
        {
            throw new InvalidOperationException(UiLanguage.Get("EditHistoryChanged"));
        }
        return RestoreHistory(undo, true, expectedId);
    }
}
