using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal static partial class AssetOperations
{
    private static ImportedFiles? RetainDeletedResources(ProjectFile file, ProjectDocument next, AssetFileEdit transaction)
    {
        var current = file.Document;
        if (current.Resources.Length <= next.Resources.Length || !current.Folders.SequenceEqual(next.Folders) ||
            current.Assets != next.Assets || current.Scripts != next.Scripts || current.Graphs != next.Graphs ||
            current.Timelines != next.Timelines)
        {
            return null;
        }
        var remaining = next.Resources.ToHashSet();
        var removed = current.Resources.Where(resource => !remaining.Contains(resource)).ToArray();
        if (removed.Length != current.Resources.Length - next.Resources.Length ||
            removed.Any(resource => resource.Origin is not null || resource.Missing || !RigResources.Recognizes(resource)))
        {
            return null;
        }
        var history = new ImportedFiles(file, [], []);
        history.RetainDeleted(file, removed, transaction);
        return history;
    }

    public static bool Restore(ProjectFile file, ProjectDocument target, HashSet<Guid> generated, bool undo)
    {
        var current = file.Document;
        if (current.TimelineId != target.TimelineId)
        {
            return false;
        }
        var from = Locations(current);
        var to = Locations(target);
        var moved = from.Where(pair => to.TryGetValue(pair.Key, out var path) && path != pair.Value).ToArray();
        if (moved.Length > 0 && from.Keys.ToHashSet().SetEquals(to.Keys))
        {
            foreach (var (_, path) in moved)
            {
                if (path.Length != 0 && !Path.Exists(AssetDisk.Resolve(file.DirectoryPath, path)))
                {
                    throw new IOException(UiLanguage.Format("ProjectFileExternalChanges", path));
                }
            }
            Apply(file, target, restoring: true, out _);
            return true;
        }
        var created = undo ? current : target;
        var added = (undo ? from.Keys.Except(to.Keys) : to.Keys.Except(from.Keys))
            .Where(generated.Contains).ToArray();
        if (added.Length == 0)
        {
            return false;
        }
        var paths = undo ? from : to;
        AssetDatabase.WriteMetadata(file);
        using var transaction = new AssetFileEdit(file.DirectoryPath);
        foreach (var id in added.OrderBy(id => undo ? -paths[id].Length : paths[id].Length))
        {
            var text = created.Scripts.FirstOrDefault(item => item.Id == id)?.Source ??
                created.Resources.FirstOrDefault(item => item.Id == id)?.Source;
            transaction.RestoreGenerated(paths[id], text, create: !undo);
        }
        AssetDatabase.WriteMetadata(file with { Document = target });
        transaction.Commit();
        return true;
    }

    private static Dictionary<Guid, string> Locations(ProjectDocument document)
    {
        var result = Files(document).ToDictionary();
        foreach (var folder in document.Folders)
        {
            result.Add(folder.Id, AssetFolders.RelativePath(document, folder.Id));
        }
        return result;
    }

    // Preserve relative path spelling such as #include "./Common.hlsli".
    private static void RestoreIncludes(ProjectDocument current, ProjectDocument target, AssetFileEdit transaction)
    {
        foreach (var item in target.Scripts.Where(s => s.Kind == "Shader" && s.Path is not null))
        {
            var old = current.Scripts.Single(s => s.Id == item.Id);
            if (old.Source != item.Source)
            {
                transaction.Rewrite(item.Path!, old.Source, item.Source);
            }
        }
        foreach (var item in target.Resources.Where(r => r.Extension == ".hlsli"))
        {
            var old = current.Resources.Single(r => r.Id == item.Id);
            if (old.Source != item.Source)
            {
                transaction.Rewrite(item.Path, old.Source, item.Source);
            }
        }
    }
}
