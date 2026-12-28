using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Library;

public sealed class LibraryCatalog
{
    private const string GROUP_CATEGORY = "NodeGroup";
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

    /// <summary>读取模板当前时间轴的画面和依赖，供授权检查与导入共用。</summary>
    public TimelineTemplate OpenTimelineTemplate(LibraryEntry entry)
    {
        var file = OpenTemplate(entry);
        var source = ScriptAssets.Normalize(file.Document);
        var visual = CollectDependencies(source, TimelineTemplate.SelectVisuals(entry.Name, source));
        if (visual.Assets.Any(asset => asset.Kind is not (AssetKind.Image or AssetKind.Video)))
        {
            throw new InvalidDataException("模板画面引用了无效的曲绘。");
        }
        return new(file with { Document = visual });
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
        var selected = new NodeGraph(nodes, edges);
        var group = CollectDependencies(source, ProjectDocument.CreateDefault(name) with
        {
            Graph = selected,
            Graphs = GraphReferences.Resolve(selected, source.Graphs)
        });
        var graphId = Guid.NewGuid();
        var definition = new GraphAsset(graphId, $"Group-{graphId:N}", selected) { Category = GROUP_CATEGORY };
        group = group with { Graph = null, Graphs = [definition, .. group.Graphs] };
        return Save(name, new(file?.Path ?? Path.Combine(personal, "group.vmusic"), group), false);
    }

    private static ProjectDocument CollectDependencies(ProjectDocument source, ProjectDocument selection)
    {
        var referenced = ProjectReferences.Nodes(selection).ToArray();
        var dependencies = referenced.Select(node => node.AssetId).OfType<Guid>()
            .Concat(ProjectReferences.Media(selection.Sequence)).ToHashSet();
        var assets = source.Assets.Where(asset => dependencies.Contains(asset.Id)).ToArray();
        if (assets.Length != dependencies.Count)
        {
            throw new InvalidDataException("节点引用的素材已移除。请重新绑定素材后保存。");
        }

        var scriptIds = referenced.Where(node => node.ScriptId.HasValue).Select(node => node.ScriptId!.Value).ToHashSet();
        // C# 文件共同编译。没有可实例化节点的公共类也可能被选区或其子图使用。
        var includeHelpers = source.Scripts.Any(script => scriptIds.Contains(script.Id) && script.Kind != "Shader");
        var scripts = source.Scripts.Where(script => scriptIds.Contains(script.Id) ||
            includeHelpers && script.Kind != "Shader" && !script.IsNode && !ScriptClassSource.IsGenerated(script.Source)).ToArray();
        return GroupFolders.Capture(source, selection with { Assets = assets, Scripts = scripts });
    }

    public bool GroupHasCode(LibraryEntry entry)
    {
        EnsureMember(entry, false);
        return OpenPackage(entry).Document.Scripts.Length != 0;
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
        var document = target?.Document ?? unsaved ?? ProjectDocument.CreateDefault("未命名工程");
        document = ScriptAssets.Normalize(document with { Graph = graph });
        var combined = new GroupInstantiation(package.Document, assetIds).Insert(document, target?.DirectoryPath, x, y);
        var copies = target is null ? [] : CopyDependencies(package, target with { Document = combined }, assetIds);
        return combined with { Assets = [.. combined.Assets, .. copies] };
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

    internal static ProjectAsset[] CopyDependencies(ProjectFile source, ProjectFile target, Dictionary<Guid, Guid> assetIds)
    {
        if (assetIds.Count == 0)
        {
            return [];
        }

        // 先收齐所有文件，再逐个移入对应的 Assets 目录。中途失败只撤销本次导入的新文件。
        var stage = Path.Combine(target.DirectoryPath, $".import-{Guid.NewGuid():N}");
        var moved = new List<string>();
        try
        {
            var copies = source.Document.Assets.Select(asset =>
            {
                var original = AssetCatalog.Resolve(source, asset);
                var copy = asset with { Id = assetIds[asset.Id] };
                var folder = AssetFolders.RelativePath(target.Document, AssetFolders.FolderOf(target.Document, copy));
                return AssetCatalog.Bind(stage, copy, original, false, folder);
            }).ToArray();

            for (var i = 0; i < copies.Length; i++)
            {
                var relative = copies[i].Path;
                var destination = AssetCatalog.Resolve(target, copies[i]);
                var folder = Path.GetDirectoryName(destination)!;
                for (var suffix = 2; Path.Exists(destination); suffix++)
                {
                    destination = Path.Combine(folder,
                        $"{Path.GetFileNameWithoutExtension(relative)} {suffix}{Path.GetExtension(relative)}");
                }
                AssetDisk.CheckPath(target.DirectoryPath, destination);
                Directory.CreateDirectory(folder);
                File.Move(Path.Combine(stage, relative), destination);
                moved.Add(destination);
                copies[i] = copies[i] with { Path = Path.GetRelativePath(target.DirectoryPath, destination).Replace('\\', '/') };
            }
            return copies;
        }
        catch
        {
            foreach (var path in moved)
            {
                File.Delete(path);
            }
            throw;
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
            if (!entry.IsTemplate)
            {
                var definitions = file.Document.Graphs;
                var group = definitions.SingleOrDefault(g => g.Category == GROUP_CATEGORY)
                    ?? throw new InvalidDataException("节点组缺少图文件。");
                file = file with
                {
                    Document = file.Document with
                    {
                        Graph = group.Graph, Graphs = definitions.Where(g => g.Id != group.Id).ToArray()
                    }
                };
            }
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
        if (document.Scripts.FirstOrDefault(script => script.Missing) is { } missing)
        {
            throw new InvalidDataException($"脚本「{missing.Label}」缺失，请先修复文件。");
        }
        foreach (var asset in document.Graphs)
        {
            ValidateNodes(asset.Graph, document);
        }
        if (document.Graph is not null)
        {
            ValidateNodes(document.Graph, document);
        }
        // 从所有定义一并出发，独立文件或其他时间轴里的循环也不能写入可复用包。
        var references = document.Graphs.Select(asset =>
            new VisualNode(Guid.NewGuid(), "Subgraph", asset.Name, 0, 0) { GraphId = asset.Id });
        var roots = document.Graph?.Nodes ?? [];
        GraphReferences.Resolve(new([.. roots, .. references], []), document.Graphs);
    }

    private static void ValidateNodes(NodeGraph graph, ProjectDocument document)
    {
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
            graph.Nodes.Any(node => node.AssetId is { } assetId && !assets.Contains(assetId) ||
                node.Kind != "Subgraph" && node.GraphId is not null))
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
                if (!template || ProjectStore.IsSupported(file))
                {
                    result.Add(new(Path.GetFileNameWithoutExtension(file), file, true, template));
                }
            }
        }

        var directory = Path.Combine(personal, category);
        if (Directory.Exists(directory))
        {
            foreach (var folder in Directory.EnumerateDirectories(directory).Order(StringComparer.CurrentCulture))
            {
                var name = Path.GetFileName(folder);
                var path = Path.Combine(folder, $"{name}.vmusic");
                if (File.Exists(path) && new DirectoryInfo(folder).LinkTarget is null && ProjectStore.IsSupported(path))
                {
                    result.Add(new(name, path, false, template));
                }
            }
        }
        return result;
    }

    private static string Category(bool template) => template ? "Templates" : "NodeGroups";
}
