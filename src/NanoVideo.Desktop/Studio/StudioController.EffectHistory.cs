using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void RecordSavedEffects()
    {
        if (File is not { } file)
        {
            return;
        }
        // Opening a project resets history. An absent effect on the redo stack cannot claim another file at the same path.
        foreach (var item in projectUndo)
        {
            item.RecordFirstSave(file);
        }
    }

    private Task CommitEffectStructureAsync(ProjectDocument before, ProjectDocument next, string action)
    {
        if (File is null || Document != before || pendingDocuments)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        var checkedProject = ProjectEditPlan.Complete(before, next);
        if (checkedProject == before)
        {
            return Task.CompletedTask;
        }
        if (!model.Modified && !HasDraft)
        {
            return CommitStructureAsync(checkedProject, action);
        }

        // Keep structural edits in memory alongside drafts so unrelated unsaved documents stay unpublished.
        ApplyStructure(TimelineFiles.Capture(before), TimelineFiles.Capture(checkedProject), action);
        return Task.CompletedTask;
    }
}
