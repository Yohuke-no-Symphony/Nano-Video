using System.Collections.Immutable;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Directory structure and stable IDs of project assets.</summary>
public static class AssetFolders
{
    public static Guid Root { get; } = new("00000000-0000-0000-0000-000000000001");

    internal static IReadOnlyList<AssetFolder> Roots { get; } = [new(Root, null, "Assets")];

    public static bool IsFixed(Guid id) => id == Root;

    public static string RelativePath(ProjectDocument document, Guid folderId)
    {
        var components = new Stack<string>();
        var index = document.Folders.ToDictionary(f => f.Id);
        while (index.Remove(folderId, out var folder))
        {
            components.Push(folder.Name);
            folderId = folder.ParentId!.Value;
        }
        if (folderId != Root)
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetFolderInvalid"));
        }
        components.Push("Assets");
        return string.Join('/', components);
    }

    internal static ProjectDocument IncludePaths(ProjectDocument document, IEnumerable<string>? extraPaths = null)
    {
        var folders = document.Folders.ToList();
        var children = folders.ToDictionary(f => (f.ParentId!.Value, f.Name.Normalize().ToUpperInvariant()), f => f.Id);
        var assignments = document.ScriptFolderIds;
        Guid Parent(string path)
        {
            var current = Root;
            foreach (var name in path.Split('/').Skip(1).SkipLast(1))
            {
                var key = (current, name.Normalize().ToUpperInvariant());
                if (!children.TryGetValue(key, out var child))
                {
                    child = Guid.NewGuid();
                    children.Add(key, child);
                    folders.Add(new(child, current, CleanName(name)));
                }
                current = child;
            }
            return current;
        }
        foreach (var relative in document.Resources.Where(r => !r.Missing && r.SubAsset is null).Select(r => r.Path)
            .Concat(document.Timelines.Select(t => t.Path)).Concat(document.Graphs.Select(g => g.Path))
            .Concat(extraPaths ?? []))
        {
            _ = Parent(relative);
        }
        foreach (var script in document.Scripts.Where(script => !script.Missing && script.Path is not null))
        {
            var folder = Parent(script.Path!);
            assignments = folder == Root ? assignments.Remove(script.Id) : assignments.SetItem(script.Id, folder);
        }
        return document with { Folders = [.. folders], ScriptFolderIds = assignments };
    }

    public static AssetFolder[] All(ProjectDocument document) => [.. Roots, .. document.Folders];

    public static IEnumerable<VisualNode> Scripts(ProjectDocument document) =>
        ScriptAssets.Normalize(document).Scripts.Select(script => script.AsNode());

    public static Guid FolderOf(ProjectDocument document, ProjectAsset asset) =>
        document.AssetFolderIds.GetValueOrDefault(asset.Id, Root);

    public static Guid FolderOf(ProjectDocument document, VisualNode script) =>
        document.ScriptFolderIds.GetValueOrDefault(script.ScriptId ?? script.Id, Root);

    public static Guid FolderOf(ProjectDocument document, ScriptAsset script) =>
        document.ScriptFolderIds.GetValueOrDefault(script.Id, Root);

    public static Guid FolderOf(ProjectDocument document, ProjectResource resource) => AssetDisk.Folder(document, resource.PhysicalPath);

    public static string DisplayName(ProjectDocument document, ProjectAsset asset) => asset.Name;

    public static Guid RootOf(ProjectDocument document, Guid folderId) =>
        RootIndex(document.Folders).TryGetValue(folderId, out var root) ? root
            : throw new InvalidDataException(LanguageCatalog.Get("AssetFolderMissing"));

    public static ProjectDocument Create(ProjectDocument document, Guid parentId, string name)
    {
        var folder = new AssetFolder(Guid.NewGuid(), parentId, CleanName(name));
        return ReplaceFolders(document, [.. document.Folders, folder]);
    }

    public static ProjectDocument Rename(ProjectDocument document, Guid folderId, string name)
    {
        var folder = Editable(document, folderId);
        return Replace(document, folder with { Name = CleanName(name) });
    }

    public static ProjectDocument Move(ProjectDocument document, Guid folderId, Guid parentId)
    {
        var folder = Editable(document, folderId);
        _ = RootOf(document, parentId);
        return Replace(document, folder with { ParentId = parentId });
    }

    public static ProjectDocument Delete(ProjectDocument document, Guid folderId)
    {
        var parent = Editable(document, folderId).ParentId!.Value;
        var directories = document.Folders.Where(folder => folder.Id != folderId)
            .Select(folder => folder.ParentId == folderId ? folder with { ParentId = parent } : folder).ToArray();
        var updated = ReplaceFolders(document, directories);
        var toRoot = Roots.Any(root => root.Id == parent);
        ImmutableDictionary<Guid, Guid> Promote(ImmutableDictionary<Guid, Guid> assignments)
        {
            var result = assignments;
            foreach (var pair in assignments.Where(pair => pair.Value == folderId))
            {
                result = toRoot ? result.Remove(pair.Key) : result.SetItem(pair.Key, parent);
            }
            return result;
        }
        return updated with { AssetFolderIds = Promote(document.AssetFolderIds), ScriptFolderIds = Promote(document.ScriptFolderIds) };
    }

    public static ProjectDocument MoveAsset(ProjectDocument document, Guid assetId, Guid folderId)
    {
        _ = Asset(document, assetId);
        _ = RootOf(document, folderId);
        var ids = document.AssetFolderIds;
        return document with { AssetFolderIds = folderId == Root ? ids.Remove(assetId) : ids.SetItem(assetId, folderId) };
    }

    public static ProjectDocument MoveScript(ProjectDocument document, Guid scriptId, Guid folderId)
    {
        document = ScriptAssets.Normalize(document);
        _ = ScriptAssets.Find(document, scriptId);
        _ = RootOf(document, folderId);
        var ids = document.ScriptFolderIds;
        return document with { ScriptFolderIds = folderId == Root ? ids.Remove(scriptId) : ids.SetItem(scriptId, folderId) };
    }

    public static ProjectDocument RenameAsset(ProjectDocument document, Guid assetId, string name)
    {
        var asset = Asset(document, assetId);
        name = CleanName(name);
        if (document.Assets.Any(other => other.Id != assetId && FolderOf(document, other) == FolderOf(document, asset) &&
            string.Equals(name, other.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetNameConflict"));
        }
        var alias = name == Path.GetFileName(asset.Path) ? null : name;
        return document with { Assets = document.Assets.Select(a => a.Id == assetId ? a with { Alias = alias } : a).ToArray() };
    }

    public static ProjectDocument RenameScript(ProjectDocument document, Guid scriptId, string name)
    {
        document = ScriptAssets.Normalize(document);
        var script = ScriptAssets.Find(document, scriptId);
        name = CleanName(name);
        if (document.Scripts.Any(other => other.Id != scriptId && FolderOf(document, other) == FolderOf(document, script) &&
            string.Equals(name, other.Label, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetScriptNameConflict"));
        }
        return ScriptAssets.Update(document, script with { Label = name });
    }

    /// <summary>Removes assignments invalidated by asset or script deletion. Empty folders stay in place.</summary>
    public static ProjectDocument Prune(ProjectDocument document)
    {
        document = ScriptAssets.Normalize(document);
        if (document.Folders is null || document.AssetFolderIds is null || document.ScriptFolderIds is null)
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetFolderIncomplete"));
        }
        if (document.Folders.Length == 0 && document.AssetFolderIds.IsEmpty && document.ScriptFolderIds.IsEmpty)
        {
            return document;
        }
        var roots = RootIndex(document.Folders);
        var assets = document.Assets.Where(a => document.AssetFolderIds.TryGetValue(a.Id, out var folder) &&
            folder != Root && roots.ContainsKey(folder)).Select(a => a.Id).ToHashSet();
        var scripts = document.Scripts.Where(n => document.ScriptFolderIds.TryGetValue(n.Id, out var folder) &&
            folder != Root && roots.ContainsKey(folder)).Select(n => n.Id).ToHashSet();
        if (assets.Count == document.AssetFolderIds.Count && scripts.Count == document.ScriptFolderIds.Count)
        {
            return document;
        }
        return document with
        {
            AssetFolderIds = document.AssetFolderIds.RemoveRange(document.AssetFolderIds.Keys.Except(assets)),
            ScriptFolderIds = document.ScriptFolderIds.RemoveRange(document.ScriptFolderIds.Keys.Except(scripts))
        };
    }

    private static ProjectAsset Asset(ProjectDocument document, Guid id) =>
        document.Assets.FirstOrDefault(asset => asset.Id == id)
            ?? throw new InvalidDataException(LanguageCatalog.Get("AssetNotFound"));

    private static AssetFolder Editable(ProjectDocument document, Guid id) =>
        document.Folders.FirstOrDefault(folder => folder.Id == id && !folder.IsRoot)
            ?? throw new InvalidDataException(LanguageCatalog.Get("AssetFolderNotEditable"));

    private static string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim() is "." or ".." || name.IndexOfAny(['/', '\\']) >= 0 ||
            name.Any(char.IsControl))
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetInvalidName"));
        }
        return name.Trim();
    }

    private static ProjectDocument Replace(ProjectDocument document, AssetFolder replacement) =>
        ReplaceFolders(document, document.Folders.Select(f => f.Id == replacement.Id ? replacement : f).ToArray());

    private static ProjectDocument ReplaceFolders(ProjectDocument document, AssetFolder[] folders)
    {
        _ = RootIndex(folders);
        return document with { Folders = folders };
    }

    // Traverse the flat directory table by parent. Unreachable directories are orphaned or part of a cycle.
    private static Dictionary<Guid, Guid> RootIndex(AssetFolder[] folders)
    {
        var names = new HashSet<(Guid, string)>();
        foreach (var folder in folders)
        {
            if (folder?.ParentId is not { } parent || folder.Id == Guid.Empty || CleanName(folder.Name) != folder.Name)
            {
                throw new InvalidDataException(LanguageCatalog.Get("AssetFolderInvalidIdentity"));
            }
            if (!names.Add((parent, folder.Name.Normalize().ToUpperInvariant())))
            {
                throw new InvalidDataException(LanguageCatalog.Get("AssetFolderNameConflict"));
            }
        }
        var children = folders.ToLookup(folder => folder.ParentId!.Value);
        var result = Roots.ToDictionary(root => root.Id, root => root.Id);
        var pending = new Queue<Guid>(result.Keys);
        while (pending.TryDequeue(out var parent))
        {
            foreach (var folder in children[parent])
            {
                if (!result.TryAdd(folder.Id, result[parent]))
                {
                    throw new InvalidDataException(LanguageCatalog.Get("AssetFolderDuplicateId"));
                }
                pending.Enqueue(folder.Id);
            }
        }
        if (result.Count != folders.Length + Roots.Count)
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetFolderInvalidParent"));
        }
        return result;
    }
}
