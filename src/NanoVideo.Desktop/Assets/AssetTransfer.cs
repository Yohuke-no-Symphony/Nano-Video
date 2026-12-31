using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Assets;

internal sealed class AssetTransfer(ProjectFile file) : IDisposable
{
    private readonly List<string> created = [];
    private readonly List<string> directories = [];
    private readonly List<string> metadata = [];
    private readonly HashSet<string> reserved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, Guid> ids = [];
    private readonly AssetFileEdit transaction = new(file.DirectoryPath);
    private ProjectDocument document = file.Document;
    private bool accepted;
    public Guid? FirstId { get; private set; }
    public IReadOnlyCollection<string> CreatedPaths => created;
    public IReadOnlyCollection<string> CreatedDirectories => directories;

    public static bool IsMedia(string path)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        try
        {
            _ = AssetCatalog.Classify(path);
            return true;
        }
        catch (NotSupportedException)
        {
            return false;
        }
    }

    public ProjectDocument Import(string[] paths, Guid destination, CancellationToken token)
    {
        foreach (var source in paths.Select(Path.GetFullPath).Distinct(StringComparer.Ordinal))
        {
            Add(source, destination);
        }
        token.ThrowIfCancellationRequested();
        return AssetDatabase.Refresh(file with { Document = document }, reloadDocuments: false,
            metadataCreated: metadata.Add).Document;

        void Add(string source, Guid parent)
        {
            token.ThrowIfCancellationRequested();
            if (Path.GetExtension(source).Equals(".meta", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            if (new FileInfo(source).LinkTarget is not null)
            {
                throw new InvalidDataException(UiLanguage.Get("ProjectPathSymlink"));
            }
            if (AssetCatalog.IsProjectPath(file, source))
            {
                // Refresh registers files already under Assets in place. Cancellation must leave those originals intact.
                return;
            }
            if (Directory.Exists(source))
            {
                var target = Path.Combine(file.DirectoryPath, AssetFolders.RelativePath(document, parent));
                if (Path.GetFullPath(target).StartsWith(Path.TrimEndingDirectorySeparator(source) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase) || Path.GetFullPath(target).Equals(source, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException(UiLanguage.Get("AssetFolderInvalid"));
                }
                var folder = AddFolder(parent, Path.GetFileName(Path.TrimEndingDirectorySeparator(source)));
                FirstId ??= folder;
                foreach (var path in Directory.EnumerateFileSystemEntries(source, "*", new EnumerationOptions
                {
                    AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Hidden, IgnoreInaccessible = false
                }))
                {
                    Add(path, folder);
                }
                return;
            }
            if (IsMedia(source))
            {
                document = AssetCatalog.Import(file with { Document = document }, source, out var item, parent, token).Document;
                var copy = AssetCatalog.Resolve(file, item);
                created.Add(copy);
                metadata.Add(copy + ".meta");
                FirstId ??= item.Id;
                return;
            }
            var targetPath = Next(parent, Path.GetFileName(source));
            var pathOnDisk = AssetDisk.Resolve(file.DirectoryPath, targetPath);
            AssetCopy.Create(source, pathOnDisk, token);
            created.Add(pathOnDisk);
        }
    }

    public ProjectDocument Copy(AssetTreeRow[] roots, Guid destination, CancellationToken token)
    {
        var all = roots.SelectMany(row => row.DescendantsAndSelf()).DistinctBy(row => row.Id).ToArray();
        var selection = all.Where(row => row.Origin is null).ToArray();
        if (roots.Any(row => !row.Copyable) || selection.Any(row => !row.Copyable))
        {
            throw new InvalidDataException(UiLanguage.Get("Missing"));
        }
        foreach (var row in selection)
        {
            ids.Add(row.Id, Guid.NewGuid());
        }
        // Copied sources regenerate their children. Resolve references to those future IDs in the same edit.
        foreach (var row in all)
        {
            if (row.Origin is { } origin)
            {
                ids.Add(row.Id, (origin with { ParentId = ids[origin.ParentId] }).StableId());
            }
        }
        var scope = $"Copy{Guid.NewGuid():N}";
        var copies = new ProjectSelectionCopy(file.Document, ids);
        var targets = new Dictionary<Guid, string>();
        foreach (var row in selection.Where(row => row.Resource?.SubAsset is null))
        {
            token.ThrowIfCancellationRequested();
            var parent = ids.GetValueOrDefault(row.ParentId!.Value, destination);
            if (row.IsFolder)
            {
                ids[row.Id] = AddFolder(parent, row.Name);
                continue;
            }
            var original = row.Timeline ? row.Name + ".nvtimeline" : row.Graph ? row.Name + ".nvgraph" : row.Name;
            targets.Add(row.Id, Next(parent, original));
        }
        var members = new List<ProjectResource>();
        reserved.UnionWith(file.Document.Resources.Where(item => item.SubAsset is not null).Select(item => item.Path.Normalize()));
        foreach (var row in selection.Where(row => row.Resource?.SubAsset is not null))
        {
            token.ThrowIfCancellationRequested();
            var resource = row.Resource!;
            var owner = targets.GetValueOrDefault(resource.SubAsset!.ParentId, resource.PhysicalPath);
            var path = AssetDisk.AvailablePath(file.DirectoryPath, owner, resource.Name,
                reserve: candidate => reserved.Add(candidate.Normalize()));
            targets.Add(row.Id, path);
            members.Add(copies.Resource(resource, path));
        }
        var contents = members.ToLookup(item => item.SubAsset!.ParentId);
        var paths = AssetDatabase.DescribeAssets(file.Document).Where(item => item.Path is not null && targets.ContainsKey(item.Id))
            .ToDictionary(item => item.Path!, item => targets[item.Id], StringComparer.OrdinalIgnoreCase);
        var sources = ScriptCopy.ForIsolation(file.Document, ids, scope, token, paths: paths);
        foreach (var row in selection.Where(row => !row.IsFolder && row.Resource?.SubAsset is null))
        {
            token.ThrowIfCancellationRequested();
            var parent = ids.GetValueOrDefault(row.ParentId!.Value, destination);
            var id = ids[row.Id];
            var relative = targets[row.Id];
            var name = Path.GetFileNameWithoutExtension(relative);
            var full = AssetDisk.Resolve(file.DirectoryPath, relative);
            if (row.Timeline)
            {
                var mapped = copies.Timeline(row.Id, name, relative);
                document = document with { Timelines = [.. document.Timelines, mapped] };
                JsonFile.Write(full, mapped, overwrite: false);
            }
            else if (row.Graph)
            {
                var mapped = row.PresetId is { } preset
                    ? EffectGraphs.Copy(GraphPresets.All.Single(item => item.Id == preset), name) with
                    {
                        Id = id, Path = relative
                    }
                    : copies.Graph(document.Graphs.Single(item => item.Id == row.Id), name, relative);
                document = document with { Graphs = [.. document.Graphs, mapped] };
                JsonFile.Write(full, mapped, overwrite: false);
            }
            else if (row.Asset is { } asset)
            {
                var mapped = asset with
                {
                    Id = id, Alias = null, Path = relative,
                    Icon = copies.Icon(asset.Icon), ImportProfile = copies.Profile(asset.ImportProfile)
                };
                document = AssetFolders.MoveAsset(document with { Assets = [.. document.Assets, mapped] }, id, parent);
                var source = AssetCatalog.Resolve(file, asset);
                if (mapped.Icon != asset.Icon && row.Extension == ".nvasset")
                {
                    Write(full, copies.ResourceSource(new(asset.Id, asset.Path, File.ReadAllText(source))));
                }
                else
                {
                    AssetCopy.Create(source, full, token);
                }
            }
            else if (row.Script)
            {
                var script = file.Document.Scripts.Single(item => item.Id == row.Id);
                if (sources.TryGetValue(script.Id, out var source))
                {
                    script = script with { Source = source };
                }
                var copy = ScriptCopy.Isolate(script, scope) with { Id = id, Path = relative, Label = name, SourceHash = null };
                document = ScriptAssets.Add(document, copy, parent);
                Write(full, copy.Source);
            }
            else if (row.Resource is { } resource)
            {
                var copy = copies.Resource(resource, relative);
                document = document with { Resources = [.. document.Resources, copy] };
                if (resource.IsText)
                {
                    Write(full, SubAssetStorage.Pack(copy, contents[copy.Id]));
                }
                else
                {
                    AssetCopy.Create(AssetDisk.Resolve(file.DirectoryPath, resource.Path), full, token);
                }
            }
            created.Add(full);
        }
        FirstId = ids[roots[0].Id];
        document = ProjectSubclips.CopyForAssets(document, file.Document, ids);
        if (members.Count > 0)
        {
            document = AssetOperations.UpdateMembers(file, document with { Resources = [.. document.Resources, .. members] }, transaction);
        }
        document = AssetOperations.UpdateIncludes(file, document, transaction, ids);
        var updated = file with { Document = document };
        AssetDatabase.WriteMetadata(updated, metadata.Add);
        return AssetDatabase.Refresh(updated, reloadDocuments: false, metadataCreated: metadata.Add).Document;
    }

    private static void Write(string path, string source)
    {
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(source);
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    private Guid AddFolder(Guid parent, string name)
    {
        var relative = Next(parent, name, true);
        document = AssetFolders.Create(document, parent, Path.GetFileName(relative));
        var full = AssetDisk.Resolve(file.DirectoryPath, relative);
        Directory.CreateDirectory(full);
        directories.Add(full);
        return document.Folders[^1].Id;
    }

    private string Next(Guid parent, string name, bool folder = false)
    {
        var path = AssetFolders.RelativePath(document, parent);
        return AssetDisk.AvailablePath(file.DirectoryPath, path, name, folder, relative =>
            !document.Assets.Any(item => AssetFolders.FolderOf(document, item) == parent &&
                item.Name.Equals(Path.GetFileName(relative), StringComparison.OrdinalIgnoreCase)) &&
            !document.Graphs.Any(item => item.Path.Equals(relative, StringComparison.OrdinalIgnoreCase)) &&
            !document.Timelines.Any(item => item.Path.Equals(relative, StringComparison.OrdinalIgnoreCase)) &&
            reserved.Add(relative));
    }

    public void Accept()
    {
        transaction.Commit();
        accepted = true;
    }

    public void Dispose()
    {
        transaction.Dispose();
        if (accepted)
        {
            return;
        }
        foreach (var path in created.Concat(metadata))
        {
            File.Delete(path);
        }
        foreach (var path in directories.AsEnumerable().Reverse())
        {
            if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any())
            {
                Directory.Delete(path);
            }
        }
    }
}
