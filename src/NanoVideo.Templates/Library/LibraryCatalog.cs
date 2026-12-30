using System.Text.Json;
using NanoVideo.Localization;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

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

    public string TargetPath(string name, bool template) =>
        ProjectCreationService.Target(Path.Combine(personal, Category(template)), name);

    public ProjectFile OpenTemplate(LibraryEntry entry)
    {
        EnsureMember(entry, true);
        return OpenPackage(entry);
    }

    /// <summary>Reads the template's current timeline and its dependencies for permission checks and import.</summary>
    public TimelineTemplate OpenTimelineTemplate(LibraryEntry entry)
    {
        var file = TimelineFiles.Prepare(OpenTemplate(entry));
        return new(file with { Document = LibraryResources.SelectTimeline(file, entry.Name) });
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
        var inputs = graph.Nodes.Where(node => selection.Contains(node.Id))
            .Select(node => node.BlackboardInputId).OfType<Guid>().ToHashSet();
        var nodes = graph.Nodes.Where(node => selection.Contains(node.Id) || inputs.Contains(node.Id)).ToArray();
        if (nodes.Length == 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("LibrarySelectionRequired"));
        }

        var ids = nodes.Select(node => node.Id).ToHashSet();
        var edges = graph.Connections.Where(edge => ids.Contains(edge.From) && ids.Contains(edge.To)).ToArray();
        var selected = new NodeGraph(nodes, edges);
        var group = LibraryResources.Collect(source, ProjectDocument.CreateDefault(name) with
        {
            Graph = selected,
            Graphs = GraphReferences.Resolve(selected, source.Graphs)
        });
        var graphId = Guid.NewGuid();
        var definition = new GraphAsset(graphId, $"Group-{graphId:N}", selected) { Category = GROUP_CATEGORY };
        group = group with { Graph = null, Graphs = [definition, .. group.Graphs] };
        return Save(name, new(file?.Path ?? Path.Combine(personal, "group.nvproj"), group), false);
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
        var source = package.Document.Graph ?? throw new InvalidDataException(LanguageCatalog.Get("LibraryMissingGraph"));
        if (source.Nodes.Length == 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("LibraryEmptyGroup"));
        }
        if ((package.Document.Assets.Length > 0 || package.Document.Resources.Length > 0) && target is null)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("LibraryProjectRequired"));
        }

        var assetIds = LibraryResources.NewIds(package.Document);
        var document = target?.Document ?? unsaved ?? ProjectDocument.CreateDefault(LanguageCatalog.Get("UntitledProject"));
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
            throw new InvalidOperationException(LanguageCatalog.Get("LibraryReadOnly"));
        }

        Directory.Delete(Path.GetDirectoryName(entry.Path)!, true);
    }

    internal static ProjectAsset[] CopyDependencies(ProjectFile source, ProjectFile target, Dictionary<Guid, Guid> assetIds)
    {
        if (assetIds.Count == 0)
        {
            return [];
        }

        // Gather all files before moving them into their Assets folders. Roll back only files created by this import.
        var stage = Path.Combine(target.DirectoryPath, $".import-{Guid.NewGuid():N}");
        var moved = new List<string>();
        try
        {
            var copies = source.Document.Assets.Select(asset =>
            {
                var original = AssetCatalog.Resolve(source, asset);
                var copy = asset with { Id = assetIds[asset.Id] };
                var folder = AssetFolders.RelativePath(target.Document, AssetFolders.FolderOf(target.Document, copy));
                return AssetCatalog.Bind(stage, copy, original, folder);
            }).ToArray();

            for (var i = 0; i < copies.Length; i++)
            {
                var relative = copies[i].Path;
                var destination = AssetCatalog.Resolve(target, copies[i]);
                var folder = Path.GetDirectoryName(destination)!;
                for (var suffix = 2; Path.Exists(destination) || Path.Exists(destination + ".meta"); suffix++)
                {
                    destination = Path.Combine(folder,
                        $"{Path.GetFileNameWithoutExtension(relative)} {suffix}{Path.GetExtension(relative)}");
                }
                AssetDisk.CheckPath(target.DirectoryPath, destination);
                Directory.CreateDirectory(folder);
                File.Move(Path.Combine(stage, relative), destination);
                moved.Add(destination);
                File.Move(Path.Combine(stage, relative) + ".meta", destination + ".meta");
                moved.Add(destination + ".meta");
                copies[i] = copies[i] with { Path = Path.GetRelativePath(target.DirectoryPath, destination).Replace('\\', '/') };
            }
            foreach (var item in source.Document.Resources.Where(r => !r.IsText))
            {
                var copy = target.Document.Resources.Single(r => r.Id == assetIds[item.Id]);
                var destination = AssetDisk.Resolve(target.DirectoryPath, copy.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                AssetCopy.Create(AssetDisk.Resolve(source.DirectoryPath, item.Path), destination);
                moved.Add(destination);
                AssetMetadata.Ensure(target.DirectoryPath, destination, copy.Id, "Resource");
                moved.Add(destination + ".meta");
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
            var graph = JsonFile.Read<NodeGraph>(entry.Path);
            file = new(entry.Path, ScriptAssets.Normalize(ProjectDocument.CreateDefault(entry.Name) with
            {
                Graph = entry.NameId is null ? graph : BuiltinLibrary.Graph(graph)
            }));
        }
        else
        {
            file = ProjectStore.Open(entry.Path);
            if (entry.NameId is not null)
            {
                file = file with { Document = BuiltinLibrary.Template(file.Document) };
            }
            if (!entry.IsTemplate)
            {
                var definitions = file.Document.Graphs;
                var group = definitions.SingleOrDefault(g => g.Category == GROUP_CATEGORY)
                    ?? throw new InvalidDataException(LanguageCatalog.Get("LibraryMissingGraphFile"));
                file = file with
                {
                    Document = file.Document with
                    {
                        Graph = group.Graph, Graphs = definitions.Where(g => g.Id != group.Id).ToArray()
                    }
                };
            }
        }

        if (entry.BuiltIn && file.Document.Assets.Length > 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("LibraryLocalMedia"));
        }
        ValidateGraph(file.Document);
        return file;
    }

    private static void ValidateGraph(ProjectDocument document)
    {
        if (document.Scripts.FirstOrDefault(script => script.Missing) is { } missing)
        {
            throw new InvalidDataException(LanguageCatalog.Format("LibraryMissingScript", missing.Label));
        }
        foreach (var asset in document.Graphs)
        {
            ValidateNodes(asset.Graph, document);
        }
        if (document.Graph is not null)
        {
            ValidateNodes(document.Graph, document);
        }
        // Check all definitions together to catch cycles in standalone files and other timelines before packaging.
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
            throw new InvalidDataException(LanguageCatalog.Get("LibraryInvalidGroup"));
        }

        var ids = graph.Nodes.Select(node => node.Id).ToHashSet();
        var assets = document.Assets.Select(asset => asset.Id).ToHashSet();
        if (ids.Count != graph.Nodes.Length ||
            graph.Connections.Any(edge => edge is null || !ids.Contains(edge.From) || !ids.Contains(edge.To)) ||
            graph.Nodes.Any(node => node.AssetId is { } assetId && node.Kind is not ("Marker" or "OnMarker" or "VfxMarker")
                && !assets.Contains(assetId) ||
                node.Kind != "Subgraph" && node.GraphId is not null))
        {
            throw new InvalidDataException(LanguageCatalog.Get("LibraryInvalidReferences"));
        }
    }

    private LibraryEntry Save(string name, ProjectFile source, bool template)
    {
        ValidateGraph(source.Document);
        var root = Path.Combine(personal, Category(template));
        var path = TargetPath(name, template);
        AssetDisk.CheckPath(Path.GetDirectoryName(personal)!, path);
        var directory = Path.GetDirectoryName(path)!;
        if (Path.Exists(directory))
        {
            throw new IOException(LanguageCatalog.Get("LibraryNameInUse"));
        }

        var stage = Path.Combine(root, $".saving-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(stage);
            AssetDatabase.CopyBinaryResources(source, stage, source.Document.Resources);
            var assets = source.Document.Assets.Select(asset =>
                AssetCatalog.Bind(stage, asset, AssetCatalog.Resolve(source, asset),
                    AssetFolders.RelativePath(source.Document, AssetFolders.FolderOf(source.Document, asset)))).ToArray();
            var document = source.Document with { Name = name, Assets = assets };
            var stagedPath = Path.Combine(stage, Path.GetFileName(path));
            var staged = ProjectStore.Persist(new(stagedPath, document));
            if (template)
            {
                new ProjectVersions(source).CopyRetained(staged, includeOutputs: false);
            }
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
            throw new InvalidDataException(LanguageCatalog.Get("LibraryMissingEntry"));
        }
    }

    private IReadOnlyList<LibraryEntry> List(bool template)
    {
        var category = Category(template);
        var bundled = Path.Combine(builtIn, category);
        var source = Path.Combine(bundled, "Builtin");
        List<LibraryEntry> result = [];
        if (IsDirectory(bundled) && IsDirectory(source))
        {
            var pattern = template ? "*.nvproj" : "*.json";
            foreach (var file in Directory.EnumerateFiles(source, pattern).Order(StringComparer.CurrentCulture))
            {
                if (ReadEntry(file, template, builtIn: true) is { } entry)
                {
                    result.Add(entry);
                }
            }
        }

        var directory = Path.Combine(personal, category);
        if (IsDirectory(personal) && IsDirectory(directory))
        {
            foreach (var folder in Directory.EnumerateDirectories(directory).Order(StringComparer.CurrentCulture))
            {
                var name = Path.GetFileName(folder);
                var path = Path.Combine(folder, $"{name}.nvproj");
                if (IsDirectory(folder) && ReadEntry(path, template, builtIn: false) is { } entry)
                {
                    result.Add(entry);
                }
            }
        }
        return result;

        static bool IsDirectory(string path) => Directory.Exists(path) && new DirectoryInfo(path).LinkTarget is null;
    }

    private static LibraryEntry? ReadEntry(string path, bool template, bool builtIn)
    {
        if (!File.Exists(path) || new FileInfo(path).LinkTarget is not null)
        {
            return null;
        }
        // Origin and name come from the catalog location, never from installed project metadata.
        var name = Path.GetFileNameWithoutExtension(path);
        var entry = new LibraryEntry(name, path, builtIn, template)
        {
            NameId = builtIn ? BuiltinLibrary.NameId(name) : null
        };
        if (builtIn && !template)
        {
            return entry;
        }
        return ProjectStore.IsSupported(path, template ? ReadMetadata : null) ? entry : null;

        void ReadMetadata(JsonElement root)
        {
            var hint = root.TryGetProperty(nameof(LibraryEntry.TemplateHint), out var text) && text.ValueKind == JsonValueKind.String
                ? text.GetString()?.Trim() : null;
            entry = entry with
            {
                TemplateCategory = root.TryGetProperty(nameof(LibraryEntry.TemplateCategory), out var category)
                    ? CategoryPath(category) : "",
                TemplateOrder = Number(nameof(LibraryEntry.TemplateOrder)) ?? int.MaxValue,
                TemplateHint = string.IsNullOrEmpty(hint) ? null : hint,
                PreviewSeconds = Number(nameof(LibraryEntry.PreviewSeconds)) is { } seconds && seconds >= 0
                    ? seconds : LibraryEntry.DEFAULT_PREVIEW_SECONDS
            };

            int? Number(string key) => root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt32(out var result) ? result : null;
        }
    }

    private static string CategoryPath(JsonElement category)
    {
        var path = category.ValueKind switch
        {
            JsonValueKind.String => category.GetString(),
            JsonValueKind.Array => string.Join('/', category.EnumerateArray()
                .Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString())),
            _ => null
        };
        return path is null ? "" : string.Join('/', path.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    private static string Category(bool template) => template ? "Templates" : "NodeGroups";
}
