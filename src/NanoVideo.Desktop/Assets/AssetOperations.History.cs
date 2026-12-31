using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal static partial class AssetOperations
{
    public static ProjectDocument? Restore(ProjectFile file, ProjectDocument target, HashSet<Guid> generated, bool undo)
    {
        var current = file.Document;
        if (current.TimelineId != target.TimelineId)
        {
            return null;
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
            return Apply(file, target, restoring: true);
        }
        var created = undo ? current : target;
        var added = (undo ? from.Keys.Except(to.Keys) : to.Keys.Except(from.Keys))
            .Where(generated.Contains).ToArray();
        if (added.Length == 0)
        {
            return null;
        }
        var paths = undo ? from : to;
        AssetDatabase.WriteMetadata(file);
        using var transaction = new AssetFileEdit(file.DirectoryPath);
        foreach (var id in added.OrderBy(id => undo ? -paths[id].Length : paths[id].Length))
        {
            var text = created.Resources.FirstOrDefault(item => item.Id == id) is { } resource
                ? SubAssetStorage.Pack(resource, created.Resources.Where(item => item.SubAsset?.ParentId == id))
                : created.Scripts.FirstOrDefault(item => item.Id == id)?.Source;
            transaction.RestoreGenerated(paths[id], text, create: !undo);
        }
        target = UpdateMembers(file, target, transaction);
        AssetDatabase.WriteMetadata(file with { Document = target });
        transaction.Commit();
        return target;
    }

    internal static bool MembersChanged(ProjectDocument current, ProjectDocument target) =>
        current.Resources != target.Resources &&
        !current.Resources.Where(r => r.SubAsset is not null).Select(r => (r.Id, r.SubAsset)).ToHashSet()
            .SetEquals(target.Resources.Where(r => r.SubAsset is not null).Select(r => (r.Id, r.SubAsset)));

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
