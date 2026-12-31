using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal static partial class AssetOperations
{
    public static ProjectDocument Apply(ProjectFile file, ProjectDocument next) => Apply(file, next, restoring: false);

    private static ProjectDocument Apply(ProjectFile file, ProjectDocument next, bool restoring)
    {
        var old = file.Document;
        AssetRelations.CheckRemoval(old, next);
        var directory = file.DirectoryPath;
        var previousFolders = old.Folders.ToDictionary(folder => folder.Id, folder => AssetFolders.RelativePath(old, folder.Id));
        var destinations = next.Folders.ToDictionary(folder => folder.Id, folder => AssetFolders.RelativePath(next, folder.Id));
        var changes = new List<(string From, string? To)>();
        var deleted = new List<string>();
        var surviving = Paths(next).Where(path => !string.IsNullOrEmpty(path)).ToArray();

        foreach (var folder in old.Folders.OrderBy(folder => previousFolders[folder.Id].Length))
        {
            var source = previousFolders[folder.Id];
            if (destinations.TryGetValue(folder.Id, out var destination))
            {
                if (source != destination)
                {
                    changes.Add((source, destination));
                }
            }
            else if (!deleted.Any(parent => source.StartsWith(parent + "/", StringComparison.Ordinal)))
            {
                var promote = old.Folders.Any(child => child.ParentId == folder.Id && destinations.ContainsKey(child.Id)) ||
                    surviving.Any(path => path.StartsWith(source + "/", StringComparison.Ordinal));
                changes.Add((source, promote ? Path.GetDirectoryName(source)!.Replace('\\', '/') : null));
                if (!promote)
                {
                    deleted.Add(source);
                }
            }
        }

        string Updated(string path)
        {
            foreach (var (from, to) in changes.OrderByDescending(pair => pair.From.Length))
            {
                if (to is not null && path.StartsWith(from + "/", StringComparison.Ordinal))
                {
                    return to + path[from.Length..];
                }
            }
            return path;
        }

        string Adjust(string? previous, string target) => previous == target ? Updated(target) : target;
        next = restoring ? next : next with
        {
            Timelines = next.Timelines.Select(item => item with
            {
                Path = Adjust(old.Timelines.FirstOrDefault(t => t.Id == item.Id)?.Path, item.Path)
            }).ToArray(),
            Graphs = next.Graphs.Select(item => item with
            {
                Path = Adjust(old.Graphs.FirstOrDefault(g => g.Id == item.Id)?.Path, item.Path)
            }).ToArray(),
            Resources = next.Resources.Select(item =>
            {
                var path = Adjust(old.Resources.FirstOrDefault(r => r.Id == item.Id)?.Path, item.Path);
                return path == item.Path ? item : item with { Path = path };
            }).ToArray(),
            Scripts = next.Scripts.Select(script =>
            {
                if (script.Path is null)
                {
                    return script;
                }
                var folder = AssetFolders.RelativePath(next, AssetFolders.FolderOf(next, script));
                var name = old.Scripts.FirstOrDefault(item => item.Id == script.Id)?.Label == script.Label
                    ? Path.GetFileName(script.Path) : script.Label + Path.GetExtension(script.Path);
                return script with { Path = $"{folder}/{name}" };
            }).ToArray(),
            Assets = next.Assets.Select(asset =>
            {
                if (asset.Origin is not null)
                {
                    return asset;
                }
                var folder = AssetFolders.RelativePath(next, AssetFolders.FolderOf(next, asset));
                var rename = old.Assets.FirstOrDefault(item => item.Id == asset.Id)?.Alias != asset.Alias;
                var name = rename ? asset.Name : Path.GetFileName(asset.Path);
                if (!Path.GetExtension(name).Equals(Path.GetExtension(asset.Path), StringComparison.OrdinalIgnoreCase))
                {
                    name += Path.GetExtension(asset.Path);
                }
                return asset with { Path = $"{folder}/{name}", Alias = rename ? null : asset.Alias };
            }).ToArray()
        };
        // Keep the script analysis and resource dependency caches when only the surrounding folders changed.
        next = next with
        {
            Scripts = old.Scripts.SequenceEqual(next.Scripts) ? old.Scripts : next.Scripts,
            Resources = old.Resources.SequenceEqual(next.Resources) ? old.Resources : next.Resources,
            Assets = old.Assets.SequenceEqual(next.Assets) ? old.Assets : next.Assets,
            Timelines = old.Timelines.SequenceEqual(next.Timelines) ? old.Timelines : next.Timelines,
            Graphs = old.Graphs.SequenceEqual(next.Graphs) ? old.Graphs : next.Graphs
        };
        var targets = Files(next).ToDictionary();
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var relative in targets.Values.Concat(destinations.Values).Where(path => path.Length > 0))
        {
            if (!unique.Add(relative))
            {
                throw new IOException(UiLanguage.Get("AssetFileExists"));
            }
            AssetDisk.Resolve(directory, relative);
        }
        foreach (var (id, relative) in destinations)
        {
            var path = AssetDisk.Resolve(directory, relative);
            if (!previousFolders.ContainsKey(id) && (Path.Exists(path) || Path.Exists(path + ".meta")))
            {
                throw new IOException(UiLanguage.Get("AssetFileExists"));
            }
        }
        AssetDatabase.WriteMetadata(file);
        using var transaction = new AssetFileEdit(directory);
        foreach (var (from, to) in changes)
        {
            if (changes.Any(parent => parent.From != from && from.StartsWith(parent.From + "/", StringComparison.Ordinal)))
            {
                continue;
            }
            if (to is not null && !destinations.ContainsValue(to) && to != "Assets")
            {
                throw new InvalidDataException(UiLanguage.Get("AssetOutsideFolder"));
            }
            if (to == Path.GetDirectoryName(from)?.Replace('\\', '/'))
            {
                transaction.Promote(from);
            }
            else
            {
                transaction.Transfer(from, to);
            }
        }
        foreach (var path in destinations.Values.OrderBy(path => path.Length))
        {
            transaction.CreateDirectory(path);
        }
        foreach (var (id, source) in Files(old))
        {
            if (string.IsNullOrEmpty(source) || deleted.Any(parent => source.StartsWith(parent + "/", StringComparison.Ordinal)))
            {
                continue;
            }
            var path = Updated(source);
            var target = targets.GetValueOrDefault(id);
            if (path != target)
            {
                transaction.Transfer(path, target);
            }
        }
        if (restoring)
        {
            RestoreIncludes(old, next, transaction);
        }
        else
        {
            next = UpdateIncludes(file, next, transaction);
        }
        next = UpdateMembers(file, next, transaction);
        AssetDatabase.WriteMetadata(file with { Document = next });
        transaction.Commit();
        return next;
    }

    internal static ProjectDocument UpdateMembers(ProjectFile file, ProjectDocument next, AssetFileEdit transaction)
    {
        var before = file.Document.Resources.Where(r => r.SubAsset is not null).ToDictionary(r => r.Id);
        var changed = new HashSet<Guid>();
        foreach (var item in next.Resources)
        {
            if (item.SubAsset is not { } member)
            {
                continue;
            }
            if (before.Remove(item.Id, out var old))
            {
                // Moving the containing file changes its children's logical paths, not its bytes.
                if (old.SubAsset == member && old.Source == item.Source && old.ImportProfile == item.ImportProfile)
                {
                    continue;
                }
                changed.Add(old.SubAsset!.ParentId);
            }
            changed.Add(member.ParentId);
        }
        foreach (var removed in before.Values)
        {
            changed.Add(removed.SubAsset!.ParentId);
        }
        if (changed.Count == 0)
        {
            return next;
        }
        // Newly created and removed files are handled as a whole by the outer transaction.
        var parents = file.Document.Resources.Where(r => changed.Contains(r.Id)).ToDictionary(r => r.Id);
        var resources = next.Resources.Where(r => parents.ContainsKey(r.SubAsset?.ParentId ?? r.Id))
            .Select(r => parents.TryGetValue(r.Id, out var old) ? r with { Revision = old.Revision } : r).ToArray();
        if (resources.Length == 0)
        {
            return next;
        }
        var saved = transaction.SaveResources(file with { Document = next with { Resources = resources } })
            .ToDictionary(item => item.Id);
        return next with { Resources = next.Resources.Select(item => saved.GetValueOrDefault(item.Id, item)).ToArray() };
    }

    internal static ProjectDocument UpdateIncludes(ProjectFile file, ProjectDocument next, AssetFileEdit transaction,
        IReadOnlyDictionary<Guid, Guid>? copies = null)
    {
        if (copies is null && file.Document.Scripts == next.Scripts &&
            file.Document.Resources.Where(IsInclude).SequenceEqual(next.Resources.Where(IsInclude)))
        {
            return next;
        }
        static bool IsInclude(ProjectResource resource) => resource.Extension is ".hlsli" or ".axaml";
        var updated = ShaderIncludes.Relocate(file.Document, next, copies);
        if (ReferenceEquals(updated, next))
        {
            return next;
        }
        foreach (var (original, changed) in next.Scripts.Zip(updated.Scripts))
        {
            if (original.Source != changed.Source && changed.Path is not null)
            {
                transaction.Rewrite(changed.Path, original.Source, changed.Source);
                updated = ScriptFiles.SaveEdits(file with { Document = updated }, changed.Id).Document;
            }
        }
        var resources = updated.Resources.ToArray();
        for (var i = 0; i < resources.Length; i++)
        {
            var resource = resources[i];
            var original = next.Resources[i];
            if (original.Source != resource.Source && resource.Extension is ".axaml" or ".hlsli")
            {
                transaction.Rewrite(resource.Path, original.Source, resource.Source);
                var refreshed = AssetDatabase.SaveResources(file with { Document = updated with { Resources = [resource] } });
                resources[i] = refreshed.Document.Resources.Single();
            }
        }
        return updated with { Resources = resources };
    }

    private static IEnumerable<string> Paths(ProjectDocument document) => Files(document).Select(pair => pair.Value);

    private static IEnumerable<KeyValuePair<Guid, string>> Files(ProjectDocument document)
    {
        foreach (var item in document.Timelines)
        {
            yield return new(item.Id, item.Path);
        }
        foreach (var item in document.Graphs)
        {
            yield return new(item.Id, item.Path);
        }
        foreach (var item in document.Resources.Where(r => r.SubAsset is null))
        {
            yield return new(item.Id, item.Path);
        }
        foreach (var item in document.Scripts.Where(script => script.Path is not null))
        {
            yield return new(item.Id, item.Path!);
        }
        foreach (var item in document.Assets)
        {
            yield return new(item.Id, item.Path);
        }
    }
}
