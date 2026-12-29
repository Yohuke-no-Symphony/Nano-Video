using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal async Task<Guid?> PublishMediaAsync(MediaBindingPlan bindings, bool saveProject, string action,
        Action enterCommit, CancellationToken token, ProjectDocument? placement = null)
    {
        var file = bindings.Original;
        if (!bindings.HasChanges)
        {
            if (placement is not null && placement != file.Document)
            {
                if (File != file || closing)
                {
                    throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
                }
                token.ThrowIfCancellationRequested();
                enterCommit();
                Edit(placement, null, timelineAction: "HistoryPlace");
            }
            return null;
        }
        var project = ProjectId;
        var revision = Revision;
        using var plan = await Task.Run(() => ProjectWritePlan.PrepareMedia(bindings, saveProject, token), token);
        if (File != file || project != ProjectId || revision != Revision || HasDraft || pendingDocuments || closing)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        var copied = plan.Result.Document.Assets.Where(a => bindings.Copies.ContainsKey(a.Id))
            .Select(asset => AssetCatalog.Resolve(plan.Result, asset)).ToArray();
        var beforePlacement = plan.Result.Document;
        var final = placement is null ? beforePlacement : ProjectEditPlan.Complete(beforePlacement,
            beforePlacement with { Sequence = placement.Sequence, MasterId = placement.MasterId });
        bindings.CheckSources();
        token.ThrowIfCancellationRequested();
        enterCommit();
        using var transfer = new AssetFileEdit(file.DirectoryPath);
        ImportedFiles? historyFiles = null;
        var result = plan.Commit(afterPublish: updated =>
        {
            historyFiles = new ImportedFiles(updated, copied, [], persistOnRestore: saveProject);
            if (bindings.Previous is { } previous)
            {
                historyFiles.PreservePrevious(file, previous, transfer);
            }
        });
        transfer.Commit();
        if (saveProject)
        {
            File = result;
            saved = result.Document;
            saveTime = DateTime.UtcNow;
            ApplyStructure(TimelineFiles.Capture(file.Document), saved, action, historyFiles);
            Persisted?.Invoke();
        }
        else
        {
            RecordProject(file.Document, result.Document, action, historyFiles);
            if (final != beforePlacement)
            {
                RecordTimeline(beforePlacement, "HistoryPlace");
            }
            Apply(final, reusePreview: true);
        }
        var editId = projectUndo.Peek().Id;
        RememberAssetState();
        if (saveProject)
        {
            await SyncScriptProjectAsync(result);
        }
        return editId;
    }
}
