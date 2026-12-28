using System.Collections.Immutable;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

/// <summary>工程资产的目录结构及稳定标识。</summary>
public static class AssetFolders
{
    public static Guid VisualRoot { get; } = new("00000000-0000-0000-0000-000000000001");
    public static Guid ScriptRoot { get; } = new("00000000-0000-0000-0000-000000000002");
    public static Guid AudioRoot { get; } = new("00000000-0000-0000-0000-000000000003");

    public static Guid GraphRoot { get; } = new("00000000-0000-0000-0000-000000000004");
    public static Guid TimelineRoot { get; } = new("00000000-0000-0000-0000-000000000005");

    public static Guid MediaRoot { get; } = new("00000000-0000-0000-0000-000000000006");
    public static Guid VideoRoot { get; } = new("00000000-0000-0000-0000-000000000007");
    public static Guid MidiRoot { get; } = new("00000000-0000-0000-0000-000000000008");
    public static Guid EffectRoot { get; } = new("00000000-0000-0000-0000-000000000009");

    internal static IReadOnlyList<AssetFolder> Roots { get; } =
    [
        new(TimelineRoot, null, "时间线"), new(MediaRoot, null, "媒体"), new(EffectRoot, null, "特效图"),
        new(GraphRoot, null, "子图"), new(ScriptRoot, null, "脚本"),
        new(VisualRoot, MediaRoot, "图片"), new(VideoRoot, MediaRoot, "视频"),
        new(AudioRoot, MediaRoot, "音频"), new(MidiRoot, MediaRoot, "MIDI 与事件谱")
    ];

    private static readonly Dictionary<Guid, string> paths = new()
    {
        [TimelineRoot] = "Timelines", [ScriptRoot] = "Scripts", [GraphRoot] = "Graphs", [EffectRoot] = "Effects",
        [MediaRoot] = "Media", [VisualRoot] = "Media/Images", [VideoRoot] = "Media/Videos",
        [AudioRoot] = "Media/Audio", [MidiRoot] = "Media/Midi"
    };

    public static bool IsFixed(Guid id) => paths.ContainsKey(id);

    public static Guid DefaultRoot(AssetKind kind) => kind switch
    {
        AssetKind.Image => VisualRoot,
        AssetKind.Video => VideoRoot,
        AssetKind.Audio => AudioRoot,
        AssetKind.Midi => MidiRoot,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static Guid DefaultRoot(GraphKind kind) => kind == GraphKind.Subgraph ? GraphRoot : EffectRoot;

    public static string GraphDirectory(GraphKind kind) => paths[DefaultRoot(kind)];

    internal static string MediaDirectory(AssetKind kind) => "Assets/" + paths[DefaultRoot(kind)];

    public static string RelativePath(ProjectDocument document, Guid folderId)
    {
        var components = new Stack<string>();
        var index = document.Folders.ToDictionary(f => f.Id);
        while (index.Remove(folderId, out var folder))
        {
            components.Push(folder.Name);
            folderId = folder.ParentId!.Value;
        }
        if (!paths.TryGetValue(folderId, out var root))
        {
            throw new InvalidDataException("素材目录无效。");
        }
        components.Push(root);
        return "Assets/" + string.Join('/', components);
    }

    public static AssetFolder[] All(ProjectDocument document) => [.. Roots, .. document.Folders];

    public static IEnumerable<VisualNode> Scripts(ProjectDocument document) =>
        ScriptAssets.Normalize(document).Scripts.Select(script => script.AsNode());

    public static Guid FolderOf(ProjectDocument document, ProjectAsset asset) =>
        document.AssetFolderIds.GetValueOrDefault(asset.Id, DefaultRoot(asset));

    public static Guid FolderOf(ProjectDocument document, VisualNode script) =>
        document.ScriptFolderIds.GetValueOrDefault(script.ScriptId ?? script.Id, ScriptRoot);

    public static Guid FolderOf(ProjectDocument document, ScriptAsset script) =>
        document.ScriptFolderIds.GetValueOrDefault(script.Id, ScriptRoot);

    public static string DisplayName(ProjectDocument document, ProjectAsset asset) => asset.Name;

    public static Guid RootOf(ProjectDocument document, Guid folderId) =>
        RootIndex(document.Folders).TryGetValue(folderId, out var root) ? root : throw new InvalidDataException("目录不存在。");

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
        RequireRoot(document, parentId, RootOf(document, folderId));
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
        var asset = Asset(document, assetId);
        var root = DefaultRoot(asset);
        RequireRoot(document, folderId, root);
        var ids = document.AssetFolderIds;
        return document with { AssetFolderIds = folderId == root ? ids.Remove(assetId) : ids.SetItem(assetId, folderId) };
    }

    public static ProjectDocument MoveScript(ProjectDocument document, Guid scriptId, Guid folderId)
    {
        document = ScriptAssets.Normalize(document);
        _ = ScriptAssets.Find(document, scriptId);
        RequireRoot(document, folderId, ScriptRoot);
        var ids = document.ScriptFolderIds;
        return document with { ScriptFolderIds = folderId == ScriptRoot ? ids.Remove(scriptId) : ids.SetItem(scriptId, folderId) };
    }

    public static ProjectDocument RenameAsset(ProjectDocument document, Guid assetId, string name)
    {
        var asset = Asset(document, assetId);
        name = CleanName(name);
        if (document.Assets.Any(other => other.Id != assetId && FolderOf(document, other) == FolderOf(document, asset) &&
            string.Equals(name, other.Name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("当前目录已有同名素材。");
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
            throw new InvalidDataException("当前目录已有同名脚本。");
        }
        return ScriptAssets.Update(document, script with { Label = name });
    }

    /// <summary>清理素材或脚本删除后不再有效的分配。空目录保持不变。</summary>
    public static ProjectDocument Prune(ProjectDocument document)
    {
        document = ScriptAssets.Normalize(document);
        if (document.Folders is null || document.AssetFolderIds is null || document.ScriptFolderIds is null)
        {
            throw new InvalidDataException("素材目录信息不完整。");
        }
        if (document.Folders.Length == 0 && document.AssetFolderIds.IsEmpty && document.ScriptFolderIds.IsEmpty)
        {
            return document;
        }
        var roots = RootIndex(document.Folders);
        var assets = document.Assets.Where(a => document.AssetFolderIds.TryGetValue(a.Id, out var folder) &&
            folder != DefaultRoot(a) && roots.GetValueOrDefault(folder) == DefaultRoot(a)).Select(a => a.Id).ToHashSet();
        var scripts = document.Scripts.Where(n => document.ScriptFolderIds.TryGetValue(n.Id, out var folder) &&
            folder != ScriptRoot && roots.GetValueOrDefault(folder) == ScriptRoot).Select(n => n.Id).ToHashSet();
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
        document.Assets.FirstOrDefault(asset => asset.Id == id) ?? throw new InvalidDataException("素材不存在。");

    private static Guid DefaultRoot(ProjectAsset asset) => DefaultRoot(asset.Kind);

    private static AssetFolder Editable(ProjectDocument document, Guid id) =>
        document.Folders.FirstOrDefault(folder => folder.Id == id && !folder.IsRoot)
            ?? throw new InvalidDataException("目录不存在，或不能修改分类根目录。");

    private static void RequireRoot(ProjectDocument document, Guid folderId, Guid root)
    {
        if (RootOf(document, folderId) != root)
        {
            throw new InvalidDataException("请在同一分类下选择目标目录。");
        }
    }

    private static string CleanName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim() is "." or ".." || name.IndexOfAny(['/', '\\']) >= 0 ||
            name.Any(char.IsControl))
        {
            throw new InvalidDataException("名称不能为空或含有路径分隔符和控制字符。");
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

    // 按父节点遍历扁平目录表，未从分类根抵达的目录只能是孤立目录或循环。
    private static Dictionary<Guid, Guid> RootIndex(AssetFolder[] folders)
    {
        var names = new HashSet<(Guid, string)>();
        foreach (var folder in folders)
        {
            if (folder?.ParentId is not { } parent || parent == MediaRoot || folder.Id == Guid.Empty || CleanName(folder.Name) != folder.Name)
            {
                throw new InvalidDataException("目录名称或标识无效。");
            }
            if (!names.Add((parent, folder.Name.Normalize().ToUpperInvariant())))
            {
                throw new InvalidDataException("同一级目录中已有此名称。");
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
                    throw new InvalidDataException("目录标识重复。");
                }
                pending.Enqueue(folder.Id);
            }
        }
        if (result.Count != folders.Length + Roots.Count)
        {
            throw new InvalidDataException("父目录不存在，或目录之间形成了循环。");
        }
        return result;
    }
}
