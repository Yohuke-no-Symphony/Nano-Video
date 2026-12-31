using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    internal async Task CommitStructureAsync(ProjectDocument document, string action)
    {
        if (File is not { } file)
        {
            return;
        }
        await Operations.RunAsync("Tasks.CreateTimeline", context =>
            PublishStructureAsync(file, document, action, context.EnterCommit, context.CancellationToken), canCancel: true);
    }

    internal async Task<Guid> PublishStructureAsync(ProjectFile file, ProjectDocument document, string action,
        Action enterCommit, CancellationToken token)
    {
        if (pendingDocuments || HasDraft || File != file)
        {
            throw new IOException(UiLanguage.Get("ExternalChangesPending"));
        }
        var project = ProjectId;
        var revision = Revision;
        var before = TimelineFiles.Capture(file.Document);
        var next = TimelineFiles.Select(document, before.TimelineId);
        using var plan = await Task.Run(() => ProjectWritePlan.Prepare(file with { Document = next }, token), token);
        return await CommitStructurePlanAsync(file, before, plan, action, project, revision, enterCommit, token);
    }

    private async Task<Guid> CommitStructurePlanAsync(ProjectFile file, ProjectDocument before, ProjectWritePlan plan,
        string action, Guid project, long revision, Action enterCommit, CancellationToken token)
    {
        if (File != file || project != ProjectId || revision != Revision || HasDraft || pendingDocuments || closing)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        var after = plan.Result.Document;
        var added = after.Timelines.Where(t => before.Timelines.All(old => old.Id != t.Id)).Select(t => t.Path)
            .Concat(after.Assets.Where(asset => before.Assets.All(old => old.Id != asset.Id))
                .Select(asset => asset.Path))
            .Concat(after.Graphs.Where(g => before.Graphs.All(old => old.Id != g.Id)).Select(g => g.Path))
            .Concat(after.Scripts.Where(s => before.Scripts.All(old => old.Id != s.Id)).Select(s => s.Path!))
            .Concat(after.Resources.Where(r => r.SubAsset is null && before.Resources.All(old => old.Id != r.Id)).Select(r => r.Path));
        var folders = after.Folders.Where(f => before.Folders.All(old => old.Id != f.Id))
            .Select(f => AssetFolders.RelativePath(after, f.Id));
        string Resolve(string relative) => AssetDisk.Resolve(file.DirectoryPath, relative);
        // Import outputs can be shared by multiple revisions. Undo only owns the newly added sources.
        var addedFiles = added.Where(path => !AssetDisk.IsImportOutput(path)).Select(Resolve)
            .Where(path => !System.IO.File.Exists(path)).ToArray();
        var addedFolders = folders.Select(Resolve).Where(path => !Directory.Exists(path)).ToArray();
        token.ThrowIfCancellationRequested();
        enterCommit();
        ImportedFiles? files = null;
        var result = plan.Commit(afterPublish: updated =>
        {
            files = new ImportedFiles(updated, addedFiles, addedFolders, generatedDocuments: true);
            files.PreserveUpdates(updated, plan);
        });
        File = result;
        saved = result.Document;
        saveTime = DateTime.UtcNow;
        ApplyStructure(before, saved, action, files);
        var editId = projectUndo.Peek().Id;
        Persisted?.Invoke();
        RememberAssetState();
        await SyncScriptProjectAsync(result);
        return editId;
    }

    private void ApplyStructure(ProjectDocument before, ProjectDocument next, string action,
        ImportedFiles? files = null, string[]? retained = null)
    {
        var change = new ProjectChange(before, next) { Structural = true };
        var entry = new AssetHistoryEntry(change, action, files) { RetainedVersions = retained ?? [] };
        foreach (var id in change.ChangedTimelines())
        {
            entry.AlternateHistories.Add(id, new());
        }
        SwapHistories(entry);
        projectUndo.Push(entry);
        projectRedo.Clear();
        historyNeedsRebase = projectScope = true;
        Apply(next);
    }

    private async Task<ProjectDocument> RestoreStructureAsync(AssetHistoryEntry entry, ProjectDocument target, bool undo)
    {
        if (entry.Files is { } files && File is { } file)
        {
            if (pendingDocuments)
            {
                throw new IOException(UiLanguage.Get("ExternalChangesPending"));
            }
            var result = await Operations.RunAsync("Tasks.SaveProject", context => Task.Run(() =>
            {
                context.EnterCommit();
                return files.Restore(file with { Document = target }, undo);
            }));
            File = result;
            target = saved = result.Document;
            saveTime = DateTime.UtcNow;
        }
        SwapHistories(entry);
        return target;
    }

    // Shared composition history belongs to the original structure. Swap it back on project undo.
    private void SwapHistories(AssetHistoryEntry entry)
    {
        foreach (var (id, next) in entry.AlternateHistories)
        {
            if (id == Document.TimelineId)
            {
                (entry.AlternateHistories[id], history) = (history, next);
            }
            else
            {
                var view = timelineViews.GetValueOrDefault(id);
                entry.AlternateHistories[id] = view.History ?? new();
                timelineViews[id] = (view.Position, view.Range, next);
            }
        }
    }

    private ProjectDocument[] StructureHistory()
    {
        var entries = projectUndo.Concat(projectRedo).ToArray();
        return entries.SelectMany(item => new[] { item.Change.Before, item.Change.After })
            .Concat(entries.SelectMany(item => item.AlternateHistories.Values)
                .Concat(timelineViews.Values.Select(view => view.History)).Append(history)
                .Distinct().SelectMany(item => item.Snapshots))
            .Distinct<ProjectDocument>(ReferenceEqualityComparer.Instance).ToArray();
    }
}
