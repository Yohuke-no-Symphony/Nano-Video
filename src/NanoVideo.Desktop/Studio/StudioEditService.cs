using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Studio;

internal sealed class StudioEditService(StudioController studio)
{
    public ProjectEditPlan Plan(Guid? timelineId, Func<ProjectDocument, ProjectDocument> edit) =>
        ProjectEditPlan.Preview(studio.Document, studio.Revision, timelineId, edit, studio.ProjectId);

    public Guid? Commit(ProjectEditPlan plan, string action = "HistoryBatch")
    {
        var result = plan.Apply(studio.Document, studio.Revision, studio.ProjectId);
        return plan.HasChanges ? studio.CommitPlannedEdit(plan.TimelineId, result, action) : null;
    }

    public EditCheckpoint? Peek(Guid? timelineId, bool undo) => studio.HistoryCheckpoint(timelineId, undo);

    public void RestoreTimeline(Guid timelineId, bool undo, Guid expectedId) =>
        studio.RestoreTimelineEdit(timelineId, undo, expectedId);

    public Task RestoreProjectAsync(bool undo, Guid expectedId) =>
        studio.RestoreProjectEditAsync(undo, expectedId);
}
