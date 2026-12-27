using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Library;

public sealed class LibraryCatalog
{
    private readonly string personal;
    private readonly string builtIn;

    public LibraryCatalog(string directory, string? builtInRoot = null)
    {
        personal = Path.Combine(Path.GetFullPath(directory), "Library");
        builtIn = Path.GetFullPath(builtInRoot ?? AppContext.BaseDirectory);
    }

    public IReadOnlyList<LibraryEntry> ListTemplates() => List(true);

    public IReadOnlyList<LibraryEntry> ListGroups() => List(false);

    public ProjectFile OpenTemplate(LibraryEntry entry)
    {
        EnsureMember(entry, true);
        return OpenPackage(entry);
    }

    public ProjectFile CreateProject(LibraryEntry entry, string parent, string name)
    {
        var template = OpenTemplate(entry);
        return ProjectCreationService.Create(parent, template.Document with { Name = name }, template);
    }

    public LibraryEntry SaveTemplate(string name, ProjectFile source)
    {
        return Save(name, source, true);
    }

    public LibraryEntry SaveGroup(string name, ProjectFile? file, NodeGraph graph, IReadOnlySet<Guid> selection,
        ProjectDocument? unsaved = null)
    {
        var source = file?.Document ?? unsaved ?? ProjectDocument.CreateDefault(name);
        source = ScriptAssets.Normalize(source with { Graph = graph });
        graph = source.Graph!;
        var nodes = graph.Nodes.Where(node => selection.Contains(node.Id)).ToArray();
        if (nodes.Length == 0)
        {
            throw new InvalidDataException("请先在节点图选中要保存的节点。");
        }

        var ids = nodes.Select(node => node.Id).ToHashSet();
        var edges = graph.Connections.Where(edge => ids.Contains(edge.From) && ids.Contains(edge.To)).ToArray();
        var dependencies = nodes.Where(node => node.AssetId.HasValue).Select(node => node.AssetId!.Value).ToHashSet();
        var assets = source.Assets.Where(asset => dependencies.Contains(asset.Id)).ToArray();
        if (assets.Length != dependencies.Count)
        {
            throw new InvalidDataException("节点引用的素材已移除。请重新绑定素材后保存。");
        }

        var scriptIds = nodes.Where(node => node.ScriptId.HasValue).Select(node => node.ScriptId!.Value).ToHashSet();
        var group = ProjectDocument.CreateDefault(name) with
        {
            Assets = assets,
            Scripts = source.Scripts.Where(script => scriptIds.Contains(script.Id)).ToArray(),
            Graph = new(nodes, edges)
        };
        group = GroupFolders.Capture(source, group);
        return Save(name, new(file?.Path ?? Path.Combine(personal, "group.vmusic"), group), false);
    }

    public ProjectDocument InsertGroup(LibraryEntry entry, ProjectFile? target, NodeGraph graph,
        double? x = null, double? y = null, ProjectDocument? unsaved = null)
    {
        EnsureMember(entry, false);
        var package = OpenPackage(entry);
        var source = package.Document.Graph ?? throw new InvalidDataException("节点组没有节点图。");
        if (source.Nodes.Length == 0)
        {
            throw new InvalidDataException("节点组为空。");
        }
        if (package.Document.Assets.Length > 0 && target is null)
        {
            throw new InvalidOperationException("此节点组含有素材，请先创建工程。");
        }

        var assetIds = package.Document.Assets.ToDictionary(asset => asset.Id, _ => Guid.NewGuid());
        var nodeIds = source.Nodes.ToDictionary(node => node.Id, _ => Guid.NewGuid());
        // 每次插入创建独立的脚本副本，同一组内共享脚本的多个实例仍然共享一份源码。
        var scriptIds = source.Nodes.Where(node => node.ScriptId.HasValue).Select(node => node.ScriptId!.Value)
            .Distinct().ToDictionary(id => id, _ => Guid.NewGuid());
        var scripts = package.Document.Scripts.Where(script => scriptIds.ContainsKey(script.Id))
            .Select(script => script with { Id = scriptIds[script.Id], Ports = [.. script.Ports] });
        var document = target?.Document ?? unsaved ?? ProjectDocument.CreateDefault("未命名工程");
        document = ScriptAssets.Normalize(document with { Graph = graph });
        graph = document.Graph!;
        var added = Instantiate(source, graph, nodeIds, assetIds, scriptIds, x, y);
        var copies = target is null ? [] : CopyDependencies(package, target, assetIds);
        var combined = document with
        {
            Assets = [.. document.Assets, .. copies],
            Scripts = [.. document.Scripts, .. scripts],
            Graph = new([.. graph.Nodes, .. added.Nodes], [.. graph.Connections, .. added.Connections])
        };
        return GroupFolders.Merge(combined, package.Document, scriptIds, assetIds);
    }

    public void Delete(LibraryEntry entry)
    {
        EnsureMember(entry, entry.IsTemplate);
        if (entry.BuiltIn)
        {
            throw new InvalidOperationException("无法删除内置资源。");
        }

        Directory.Delete(Path.GetDirectoryName(entry.Path)!, true);
    }

    private static NodeGraph Instantiate(NodeGraph source, NodeGraph destination, Dictionary<Guid, Guid> idMap,
        Dictionary<Guid, Guid> assetIds, Dictionary<Guid, Guid> scriptIds, double? x, double? y)
    {
        var groups = source.Nodes.Where(node => node.GroupId.HasValue).Select(node => node.GroupId!.Value)
            .Distinct().ToDictionary(id => id, _ => Guid.NewGuid());
        var dx = (x ?? destination.Nodes.Select(node => node.X).DefaultIfEmpty(-195).Max() + 225)
            - source.Nodes.Min(node => node.X);
        var dy = (y ?? destination.Nodes.Select(node => node.Y).DefaultIfEmpty(40).Min())
            - source.Nodes.Min(node => node.Y);

        var nodes = source.Nodes.Select(node => node with
        {
            Id = idMap[node.Id],
            X = node.X + dx,
            Y = node.Y + dy,
            GroupId = node.GroupId is { } group ? groups[group] : null,
            AssetId = node.AssetId is { } asset ? assetIds[asset] : null,
            ScriptId = node.ScriptId is { } script ? scriptIds[script] : null,
            Settings = new(node.Settings),
            Ports = [.. node.Ports]
        }).ToArray();
        var edges = source.Connections.Select(edge => edge with
        {
            From = idMap[edge.From], To = idMap[edge.To]
        }).ToArray();
        return new(nodes, edges);
    }

    private static ProjectAsset[] CopyDependencies(ProjectFile source, ProjectFile target, Dictionary<Guid, Guid> assetIds)
    {
        if (assetIds.Count == 0)
        {
            return [];
        }

        // 整组复制完成后一次性移动，避免某一条素材缺失时只导入半个节点组。
        var key = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(target.DirectoryPath, $".import-{key}");
        var destination = Path.Combine(target.DirectoryPath, "sources", key);
        try
        {
            var copies = source.Document.Assets.Select(asset =>
            {
                var original = AssetCatalog.Resolve(source, asset);
                var copy = AssetCatalog.Bind(stage, asset with { Id = assetIds[asset.Id] }, original, false);
                return copy with { Path = $"sources/{key}/{copy.Id:N}/{Path.GetFileName(copy.Path)}" };
            }).ToArray();

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Directory.Move(Path.Combine(stage, "sources"), destination);
            return copies;
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, true);
            }
        }
    }

    private static ProjectFile OpenPackage(LibraryEntry entry)
    {
        ProjectFile file;
        if (entry.BuiltIn && !entry.IsTemplate)
        {
            file = new(entry.Path, ScriptAssets.Normalize(ProjectDocument.CreateDefault(entry.Name) with
            {
                Graph = JsonFile.Read<NodeGraph>(entry.Path)
            }));
        }
        else
        {
            file = ProjectStore.Open(entry.Path);
        }

        if (file.Document.Assets.Any(asset => asset.Linked || entry.BuiltIn))
        {
            throw new InvalidDataException("内置资源不能携带本机素材，个人资源需使用库内副本。");
        }
        ValidateGraph(file.Document);
        return file;
    }

    private static void ValidateGraph(ProjectDocument document)
    {
        if (document.Graph is not { } graph)
        {
            return;
        }

        if (graph.Nodes is null || graph.Connections is null ||
            graph.Nodes.Any(node => node is null || node.Ports is null || node.Settings is null ||
                !double.IsFinite(node.X) || !double.IsFinite(node.Y) || node.Id == Guid.Empty))
        {
            throw new InvalidDataException("节点组数据无效。");
        }

        var ids = graph.Nodes.Select(node => node.Id).ToHashSet();
        var assets = document.Assets.Select(asset => asset.Id).ToHashSet();
        if (ids.Count != graph.Nodes.Length ||
            graph.Connections.Any(edge => edge is null || !ids.Contains(edge.From) || !ids.Contains(edge.To)) ||
            graph.Nodes.Any(node => node.AssetId is { } assetId && !assets.Contains(assetId)))
        {
            throw new InvalidDataException("节点标识重复，或节点组引用了不存在的节点或素材。");
        }
    }

    private LibraryEntry Save(string name, ProjectFile source, bool template)
    {
        ValidateGraph(source.Document);
        var root = Path.Combine(personal, Category(template));
        var path = ProjectCreationService.Target(root, name);
        var directory = Path.GetDirectoryName(path)!;
        if (Path.Exists(directory))
        {
            throw new IOException("名称已被使用，请换一个名称。");
        }

        var stage = Path.Combine(root, $".saving-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(stage);
            var assets = source.Document.Assets.Select(asset =>
                AssetCatalog.Bind(stage, asset, AssetCatalog.Resolve(source, asset), false)).ToArray();
            var document = source.Document with { Name = name, Assets = assets };
            var stagedPath = Path.Combine(stage, Path.GetFileName(path));
            ProjectStore.Save(new(stagedPath, document));
            _ = ProjectStore.Open(stagedPath);
            Directory.Move(stage, directory);
            return new(name, path, false, template);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, true);
            }
        }
    }

    private void EnsureMember(LibraryEntry entry, bool template)
    {
        if (entry.IsTemplate != template || !List(template).Contains(entry))
        {
            throw new InvalidDataException("该资源已移除或不属于当前资源库。");
        }
    }

    private IReadOnlyList<LibraryEntry> List(bool template)
    {
        var category = Category(template);
        var source = Path.Combine(builtIn, category, "Builtin");
        List<LibraryEntry> result = [];
        if (Directory.Exists(source))
        {
            var pattern = template ? "*.vmusic" : "*.json";
            foreach (var file in Directory.EnumerateFiles(source, pattern).Order(StringComparer.CurrentCulture))
            {
                result.Add(new(Path.GetFileNameWithoutExtension(file), file, true, template));
            }
        }

        var directory = Path.Combine(personal, category);
        if (Directory.Exists(directory))
        {
            foreach (var folder in Directory.EnumerateDirectories(directory).Order(StringComparer.CurrentCulture))
            {
                var name = Path.GetFileName(folder);
                var path = Path.Combine(folder, $"{name}.vmusic");
                if (File.Exists(path) && new DirectoryInfo(folder).LinkTarget is null)
                {
                    result.Add(new(name, path, false, template));
                }
            }
        }
        return result;
    }

    private static string Category(bool template) => template ? "Templates" : "NodeGroups";
}
