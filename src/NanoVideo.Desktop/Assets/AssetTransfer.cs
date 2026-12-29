using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed class AssetTransfer(ProjectFile file) : IDisposable
{
    private readonly List<string> created = [];
    private readonly List<string> directories = [];
    private readonly List<string> metadata = [];
    private readonly HashSet<string> reserved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, Guid> ids = [];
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

    public ProjectDocument Import(string[] paths, Guid destination, UserSettings settings, CancellationToken token)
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
                // 已在 Assets 内的文件随本次刷新原位登记，取消任务不移除原件。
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
                var linked = AssetCatalog.CandidateKind(source) == AssetKind.Audio ? settings.LinkAudio : settings.LinkOther;
                document = AssetCatalog.Import(file with { Document = document }, source, out var item, linked, parent, token).Document;
                if (!item.Linked)
                {
                    var copy = AssetCatalog.Resolve(file, item);
                    created.Add(copy);
                    metadata.Add(copy + ".meta");
                }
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
        var selection = roots.SelectMany(row => row.DescendantsAndSelf()).ToArray();
        if (selection.Any(row => row.ReadOnly || row.IsFixed || row.Missing))
        {
            throw new InvalidDataException(UiLanguage.Get("Missing"));
        }
        foreach (var row in selection)
        {
            ids.Add(row.Id, Guid.NewGuid());
        }
        var scope = $"Copy{Guid.NewGuid():N}";
        foreach (var row in selection)
        {
            token.ThrowIfCancellationRequested();
            var parent = ids.GetValueOrDefault(row.ParentId!.Value, destination);
            var id = ids[row.Id];
            if (row.IsFolder)
            {
                ids[row.Id] = AddFolder(parent, row.Name);
                continue;
            }
            var original = row.Timeline ? row.Name + ".nvtimeline" : row.Graph ? row.Name + ".nvgraph" : row.Name;
            var relative = Next(parent, original);
            var name = Path.GetFileNameWithoutExtension(relative);
            var full = AssetDisk.Resolve(file.DirectoryPath, relative);
            if (row.Timeline)
            {
                var copy = TimelineFiles.Create(document, name, row.Id, AssetFolders.RelativePath(document, parent), linked: true);
                var timeline = copy.Timelines.Single(item => item.Id == copy.TimelineId) with { Id = id };
                var mapped = Remap(timeline);
                document = document with { Timelines = [.. document.Timelines, mapped] };
                JsonFile.Write(full, mapped, overwrite: false);
            }
            else if (row.Graph)
            {
                var graph = document.Graphs.Single(item => item.Id == row.Id);
                var mapped = Remap(graph with { Id = id, Path = relative, Name = name });
                document = document with { Graphs = [.. document.Graphs, mapped] };
                JsonFile.Write(full, mapped, overwrite: false);
            }
            else if (row.Asset is { } asset)
            {
                var mapped = asset with
                {
                    Id = id, Alias = asset.Linked ? Path.GetFileName(relative) : null, Path = asset.Linked ? asset.Path : relative
                };
                document = AssetFolders.MoveAsset(document with { Assets = [.. document.Assets, mapped] }, id, parent);
                if (asset.Linked)
                {
                    continue;
                }
                AssetCopy.Create(AssetCatalog.Resolve(file, asset), full, token);
            }
            else if (row.Script)
            {
                var script = file.Document.Scripts.Single(item => item.Id == row.Id);
                var copy = ScriptCopy.Isolate(script, scope) with { Id = id, Path = relative, Label = name, SourceHash = null };
                document = ScriptAssets.Add(document, copy, parent);
                Write(full, copy.Source);
            }
            else if (row.Resource is { } resource)
            {
                var source = resource.Extension is ".nvstyle" or ".nvmat" ? RemapSource(resource.Source, id) : resource.Source;
                var copy = resource with { Id = id, Path = relative, Source = source, Revision = null };
                document = document with { Resources = [.. document.Resources, copy] };
                if (resource.IsText)
                {
                    Write(full, source);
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
        using var transaction = new AssetFileEdit(file.DirectoryPath);
        document = AssetOperations.UpdateIncludes(file, document, transaction, ids);
        transaction.Commit();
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

    private T Remap<T>(T value)
    {
        var node = JsonSerializer.SerializeToNode(value)!;
        Rewrite(node);
        return node.Deserialize<T>()!;
    }

    private string RemapSource(string source, Guid id)
    {
        var node = JsonNode.Parse(source)!.AsObject();
        Rewrite(node);
        node["Id"] = id;
        return node.ToJsonString(new() { WriteIndented = true });
    }

    private void Rewrite(JsonNode? node)
    {
        if (node is JsonObject properties)
        {
            foreach (var value in properties.Select(pair => pair.Value).ToArray())
            {
                Rewrite(value);
            }
        }
        else if (node is JsonArray items)
        {
            foreach (var item in items.ToArray())
            {
                Rewrite(item);
            }
        }
        else if (node is JsonValue value && Guid.TryParse(value.ToString(), out var id) && ids.TryGetValue(id, out var target))
        {
            value.ReplaceWith(target);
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

    public void Accept() => accepted = true;

    public void Dispose()
    {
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
