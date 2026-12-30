using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

internal static class GroupFolders
{
    internal static ProjectDocument Capture(ProjectDocument source, ProjectDocument group)
    {
        var selected = AssetFolders.Prune(group with
        {
            Folders = source.Folders,
            AssetFolderIds = source.AssetFolderIds,
            ScriptFolderIds = source.ScriptFolderIds
        });
        var byId = selected.Folders.ToDictionary(folder => folder.Id);
        var used = new HashSet<Guid>();
        var graphFolders = selected.Graphs.Select(asset => AssetDisk.Folder(source, asset.Path))
            .Concat(selected.Resources.Select(r => AssetFolders.FolderOf(source, r)))
            .Concat(selected.Timelines.Select(t => AssetDisk.Folder(source, t.Path)));
        foreach (var folderId in selected.AssetFolderIds.Values.Concat(selected.ScriptFolderIds.Values).Concat(graphFolders))
        {
            var current = folderId;
            while (byId.TryGetValue(current, out var folder) && used.Add(current))
            {
                current = folder.ParentId!.Value;
            }
        }
        return selected with { Folders = selected.Folders.Where(folder => used.Contains(folder.Id)).ToArray() };
    }

    internal static ProjectDocument Merge(ProjectDocument target, ProjectDocument group,
        Dictionary<Guid, Guid> scriptIds, Dictionary<Guid, Guid> assetIds)
    {
        if (group.Folders.Length == 0)
        {
            return target;
        }

        // Merge by parent folder and name to reuse folders when inserting the same node group repeatedly.
        var children = group.Folders.ToLookup(folder => folder.ParentId!.Value);
        var folders = target.Folders.ToList();
        var paths = folders.ToDictionary(folder => (folder.ParentId!.Value, folder.Name.Normalize().ToUpperInvariant()),
            folder => folder.Id);
        var ids = AssetFolders.Roots.ToDictionary(root => root.Id, root => root.Id);
        var pending = new Queue<Guid>(ids.Keys);
        while (pending.TryDequeue(out var parent))
        {
            foreach (var folder in children[parent])
            {
                var key = (ids[parent], folder.Name.Normalize().ToUpperInvariant());
                if (!paths.TryGetValue(key, out var id))
                {
                    id = Guid.NewGuid();
                    folders.Add(folder with { Id = id, ParentId = ids[parent] });
                    paths.Add(key, id);
                }
                ids.Add(folder.Id, id);
                pending.Enqueue(folder.Id);
            }
        }
        return target with
        {
            Folders = folders.ToArray(),
            AssetFolderIds = target.AssetFolderIds.SetItems(group.AssetFolderIds.Select(pair =>
                KeyValuePair.Create(assetIds[pair.Key], ids[pair.Value]))),
            ScriptFolderIds = target.ScriptFolderIds.SetItems(group.ScriptFolderIds
                .Where(pair => scriptIds.ContainsKey(pair.Key))
                .Select(pair => KeyValuePair.Create(scriptIds[pair.Key], ids[pair.Value])))
        };
    }
}
