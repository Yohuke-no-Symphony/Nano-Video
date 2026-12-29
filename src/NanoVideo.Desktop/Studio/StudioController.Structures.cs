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
        var before = TimelineFiles.Capture(file.Document);
        var next = TimelineFiles.Select(document, before.TimelineId);
        if (pendingDocuments)
        {
            throw new IOException(UiLanguage.Get("ExternalChangesPending"));
        }
        var (result, files) = await Operations.RunAsync("Tasks.CreateTimeline", context => Task.Run(() =>
        {
            context.EnterCommit();
            var project = ProjectStore.Persist(file with { Document = next });
            var after = project.Document;
            var added = after.Timelines.Where(t => before.Timelines.All(old => old.Id != t.Id)).Select(t => t.Path)
                .Concat(after.Graphs.Where(g => before.Graphs.All(old => old.Id != g.Id)).Select(g => g.Path))
                .Concat(after.Scripts.Where(s => before.Scripts.All(old => old.Id != s.Id)).Select(s => s.Path!))
                .Concat(after.Resources.Where(r => before.Resources.All(old => old.Id != r.Id)).Select(r => r.Path));
            var folders = after.Folders.Where(f => before.Folders.All(old => old.Id != f.Id))
                .Select(f => AssetFolders.RelativePath(after, f.Id));
            string Resolve(string relative) => AssetDisk.Resolve(project.DirectoryPath, relative);
            return (project, new ImportedFiles(project, added.Select(Resolve), folders.Select(Resolve), generatedDocuments: true));
        }));
        if (File != file)
        {
            throw new InvalidOperationException(UiLanguage.Get("CompositionChanged"));
        }
        saved = result.Document;
        saveTime = DateTime.UtcNow;
        ApplyStructure(before, saved, action, files);
        Persisted?.Invoke();
        RememberAssetState();
        await SyncScriptProjectAsync(result);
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
            target = saved = result.Document;
            saveTime = DateTime.UtcNow;
        }
        SwapHistories(entry);
        return target;
    }

    // 更新一个共享合成后，其原来的编辑记录只适用于旧结构。项目撤销时一起交换回来。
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
