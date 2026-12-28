using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class AssetDisk
{
    public static void CheckPath(string directory, string fullPath)
    {
        var relative = Path.GetRelativePath(directory, fullPath);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectPathOutsideFolder"));
        }
        foreach (var component in relative.Split(Path.DirectorySeparatorChar))
        {
            directory = Path.Combine(directory, component);
            if (new FileInfo(directory).LinkTarget is not null)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ProjectPathSymlink"));
            }
        }
    }

    public static ProjectFile Materialize(ProjectFile file) => Materialize(file, null);

    internal static ProjectFile Materialize(ProjectFile file, ProjectUpgrade? upgrade)
    {
        var document = file.Document;
        foreach (var folder in AssetFolders.All(document))
        {
            var path = Path.Combine(file.DirectoryPath, AssetFolders.RelativePath(document, folder.Id));
            CheckPath(file.DirectoryPath, path);
            Directory.CreateDirectory(path);
        }
        var assets = document.Assets.Select(asset =>
        {
            if (asset.Linked)
            {
                return asset;
            }
            var source = AssetCatalog.Resolve(file, asset);
            var folder = AssetFolders.RelativePath(document, AssetFolders.FolderOf(document, asset));
            var target = Path.Combine(file.DirectoryPath, folder, Path.GetFileName(source));
            CheckPath(file.DirectoryPath, target);
            if (!File.Exists(source))
            {
                return asset;
            }
            if (source != target)
            {
                CheckPath(file.DirectoryPath, source);
                for (var i = 2; File.Exists(target); i++)
                {
                    target = Path.Combine(file.DirectoryPath, folder,
                        $"{Path.GetFileNameWithoutExtension(source)} {i}{Path.GetExtension(source)}");
                }
                if (asset.Path.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    File.Move(source, target);
                    upgrade?.Moved(source, target);
                }
                else
                {
                    File.Copy(source, target);
                    upgrade?.Copied(target);
                }
            }
            return asset with { Path = Relative(file, target), Fingerprint = Stamp(target) };
        }).ToArray();
        return file with { Document = document with { Assets = assets } };
    }

    public static Guid Folder(ProjectDocument document, string path, Guid root)
    {
        var folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
        return document.Folders.FirstOrDefault(f => AssetFolders.RelativePath(document, f.Id) == folder)?.Id ?? root;
    }

    public static ProjectFile Refresh(ProjectFile file, bool reloadDocuments = true)
    {
        var root = Path.Combine(file.DirectoryPath, "Assets");
        if (!Directory.Exists(root))
        {
            return file;
        }
        CheckPath(file.DirectoryPath, root);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden,
            IgnoreInaccessible = false
        };
        var files = Directory.EnumerateFiles(root, "*", options).Order(StringComparer.Ordinal).ToArray();
        var document = file.Document;
        var directories = AssetFolders.All(document).ToDictionary(f => AssetFolders.RelativePath(document, f.Id),
            f => f.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var path in Directory.EnumerateDirectories(root, "*", options).Order(StringComparer.Ordinal))
        {
            var relative = Relative(file, path);
            if (!directories.ContainsKey(relative) &&
                directories.TryGetValue(Relative(file, Path.GetDirectoryName(path)!), out var parent) && parent != AssetFolders.MediaRoot)
            {
                document = AssetFolders.Create(document, parent, Path.GetFileName(path));
                directories[relative] = document.Folders[^1].Id;
            }
        }

        var media = document.Assets.ToList();
        var known = media.ToDictionary(a => a.Id);
        var paths = media.Where(a => !a.Linked).ToDictionary(a => AssetCatalog.Resolve(file, a), a => a.Id,
            StringComparer.OrdinalIgnoreCase);
        var missing = media.Where(a => !a.Linked && !File.Exists(AssetCatalog.Resolve(file, a)) &&
            a.Fingerprint != null).ToLookup(a => a.Fingerprint);
        var candidates = files.Where(path => !paths.ContainsKey(path)).ToLookup(Stamp);
        var timelines = new List<TimelineDocument>();
        var graphs = new List<GraphAsset>();
        foreach (var path in files)
        {
            var relative = Relative(file, path);
            if (relative.StartsWith("Assets/Timelines/") && relative.EndsWith(".nvtimeline", StringComparison.OrdinalIgnoreCase))
            {
                if (reloadDocuments)
                {
                    var timeline = JsonFile.Read<TimelineDocument>(path);
                    timelines.Add(timeline with { Path = relative, Name = Path.GetFileNameWithoutExtension(path) });
                }
                continue;
            }
            if ((relative.StartsWith("Assets/Graphs/") || relative.StartsWith("Assets/Effects/")) &&
                relative.EndsWith(".nvgraph", StringComparison.OrdinalIgnoreCase))
            {
                if (reloadDocuments)
                {
                    var graph = JsonFile.Read<GraphAsset>(path);
                    _ = TimelineFiles.Resolve(file.DirectoryPath, relative, AssetFolders.GraphDirectory(graph.Kind), ".nvgraph");
                    graphs.Add(graph with { Path = relative, Name = Path.GetFileNameWithoutExtension(path) });
                }
                continue;
            }
            var stamp = Stamp(path);
            var existing = paths.TryGetValue(path, out var id) ? known[id] : null;
            AssetKind kind;
            try
            {
                kind = existing?.Fingerprint == stamp ? existing.Kind : AssetCatalog.Classify(path);
            }
            catch (NotSupportedException)
            {
                continue;
            }
            var moved = missing[stamp].Where(a => a.Kind == kind).ToArray();
            var asset = existing ?? (moved.Length == 1 && candidates[stamp].Count() == 1 ? moved[0] :
                new ProjectAsset(Guid.NewGuid(), kind, relative, false));
            known[asset.Id] = asset with { Path = relative, Fingerprint = stamp };
            if (directories.TryGetValue(Relative(file, Path.GetDirectoryName(path)!), out var folder))
            {
                document = document with { AssetFolderIds = document.AssetFolderIds.SetItem(asset.Id, folder) };
            }
        }

        document = document with { Assets = known.Values.ToArray() };
        if (reloadDocuments && document.TimelineFiles.Length > 0)
        {
            if (timelines.Count == 0 || timelines.Select(t => t.Id).Distinct().Count() != timelines.Count ||
                graphs.Select(g => g.Id).Distinct().Count() != graphs.Count)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ProjectInvalidAssetIndex"));
            }
            var tabOrder = document.Timelines.Select((t, index) => (t.Id, index))
                .ToDictionary(item => item.Id, item => item.index);
            var ordered = timelines.OrderBy(t => tabOrder.GetValueOrDefault(t.Id, int.MaxValue)).ToArray();
            var active = ordered.Any(t => t.Id == document.TimelineId) ? document.TimelineId : ordered[0].Id;
            document = TimelineFiles.Activate(document with { Timelines = ordered, Graphs = [.. graphs] }, active);
        }
        file = file with { Document = document };
        if (reloadDocuments && document.TimelineFiles.Length > 0)
        {
            file = TimelineFiles.Index(file);
        }
        file = ScriptFiles.Refresh(file);
        document = file.Document;
        foreach (var script in document.Scripts)
        {
            if (script.Path is { } path)
            {
                var parent = Folder(document, path, AssetFolders.ScriptRoot);
                document = document with { ScriptFolderIds = document.ScriptFolderIds.SetItem(script.Id, parent) };
            }
        }
        document = AssetFolders.Prune(document);
        ProjectReferences.ValidateGraphFiles(document.Graphs);
        CompositionGraph.Validate(document);
        return file with { Document = document };
    }

    private static string Stamp(string path)
    {
        var entry = new FileInfo(path);
        return $"{entry.Length}/{entry.LastWriteTimeUtc.Ticks}";
    }

    private static string Relative(ProjectFile file, string path) =>
        Path.GetRelativePath(file.DirectoryPath, path).Replace('\\', '/');
}
