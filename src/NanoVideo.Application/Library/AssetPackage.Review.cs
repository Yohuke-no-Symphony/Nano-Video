using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public sealed partial class AssetPackage
{
    public AssetImportReview Review(ProjectFile target, CancellationToken token = default) =>
        Review(target, new Dictionary<Guid, Guid>(), token);

    internal AssetImportReview Review(ProjectFile target, IReadOnlyDictionary<Guid, Guid> replacements, CancellationToken token)
    {
        if (replacements.Keys.Except(Manifest.External.Select(item => item.Id)).Any())
        {
            throw Conflict(MANIFEST);
        }
        token.ThrowIfCancellationRequested();
        var file = Normalize(target);
        var directory = AssetDatabase.CreateDirectory(file, token);
        var catalog = directory.Assets.ToDictionary(item => item.Id);
        var resources = file.Document.Resources.ToDictionary(item => item.Id);
        var entries = Manifest.Files.ToDictionary(item => item.Id);
        var affected = directory.Usages.ToLookup(item => item.AssetId, item => catalog[item.OwnerId].Path!);
        var occupied = catalog.Values.Where(item => item.Path is not null)
            .ToDictionary(item => item.Path!.Normalize(), StringComparer.OrdinalIgnoreCase);
        var payload = VersionSource.Enumerate(file.Document).ToDictionary(item => item.Id);
        var revisions = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var available = new HashSet<Guid>();
        var updatable = new HashSet<Guid>();
        var result = new List<AssetImportItem>();
        foreach (var reference in Manifest.Files.Select(item => AssetPackageReference.Describe(package, item.Id, item.Path, item.Kind))
            .Concat(Manifest.External))
        {
            token.ThrowIfCancellationRequested();
            var id = replacements.GetValueOrDefault(reference.Id, reference.Id);
            if (!catalog.TryGetValue(id, out var local) || local.Type.ToString() != reference.Kind ||
                local.Path is not { } relative || id == reference.Id && !string.Equals(Path.GetExtension(relative), Path.GetExtension(reference.Path),
                    StringComparison.OrdinalIgnoreCase) && local.Type != AssetType.Folder)
            {
                continue;
            }
            var resource = resources.GetValueOrDefault(id);
            if (entries.TryGetValue(reference.Id, out var entry))
            {
                var owner = entry.SubAsset is { } member
                    ? replacements.GetValueOrDefault(member.ParentId, member.ParentId) : (Guid?)null;
                if (resource?.SubAsset?.ParentId != owner)
                {
                    continue;
                }
            }
            var path = AssetDisk.Resolve(file.DirectoryPath, resource?.PhysicalPath ?? relative);
            if (!revisions.ContainsKey(path + ".meta"))
            {
                if (local.Type != AssetType.Folder)
                {
                    revisions[path] = TimelineFiles.Revision(path);
                }
                revisions[path + ".meta"] = TimelineFiles.Revision(path + ".meta");
            }
            if (!local.Missing)
            {
                // Updates must serve existing consumers. Skips must serve the incoming ones.
                var current = AssetPackageReference.Describe(file.Document, id, relative, reference.Kind);
                if (current.CanReplace(reference))
                {
                    available.Add(reference.Id);
                }
                if (reference.CanReplace(current))
                {
                    updatable.Add(reference.Id);
                }
            }
        }
        var invalid = replacements.Keys.Except(available).FirstOrDefault();
        if (invalid != Guid.Empty)
        {
            throw Conflict(Manifest.External.Single(item => item.Id == invalid).Path);
        }
        foreach (var entry in Manifest.Files)
        {
            token.ThrowIfCancellationRequested();
            var local = catalog.GetValueOrDefault(entry.Id);
            var existing = local ?? occupied.GetValueOrDefault(entry.Path.Normalize());
            AssetImportAction[] actions;
            if (local is null)
            {
                actions = [AssetImportAction.Import, AssetImportAction.Skip, AssetImportAction.Copy];
            }
            else if (!updatable.Contains(entry.Id))
            {
                actions = [AssetImportAction.Copy, AssetImportAction.Skip];
            }
            else if (entry.Kind == FOLDER || Same(entry))
            {
                actions = [AssetImportAction.Reuse, AssetImportAction.Skip, AssetImportAction.Copy];
            }
            else
            {
                actions = [AssetImportAction.Update, AssetImportAction.Skip, AssetImportAction.Copy];
            }
            result.Add(new(entry.Id, entry.Path, entry.Kind, entry.Dependencies, entry.Length,
                existing?.Path, entry.Path, actions[0], actions, entry.Dependencies.Where(id =>
                    !available.Contains(id) && !entries.ContainsKey(id)).ToArray(),
                affected[entry.Id].Distinct().Order(StringComparer.Ordinal).ToArray()));
        }
        var items = result.ToArray();
        var paths = Destinations(target, items, items.ToDictionary(item => item.Id, item => item.Suggested), replacements);
        return new(this, target, items.Select(item => item with { TargetPath = paths[item.Id] }).ToArray(), available, revisions, replacements);

        bool Same(AssetPackageFile entry)
        {
            var source = payload[entry.Id];
            if (file.Document.Resources.FirstOrDefault(item => item.Id == entry.Id) is { } resource &&
                (resource.ImportProfile != entry.ImportProfile || resource.Origin != entry.Origin))
            {
                return false;
            }
            if (source.Content is null)
            {
                if (entry.Media is { } media)
                {
                    var current = file.Document.Assets.Single(item => item.Id == entry.Id);
                    if (current.Alias != media.Alias || current.ImportSettings != media.ImportSettings ||
                        current.ImportProfile != media.ImportProfile || current.Origin != media.Origin || current.Icon != media.Icon ||
                        Manifest.Subclips.Any(clip => clip.Selection.AssetId == entry.Id && !file.Document.Subclips.Contains(clip)))
                    {
                        return false;
                    }
                }
                return revisions[AssetDisk.Resolve(file.DirectoryPath, source.Path)] == entry.Digest;
            }
            using var data = Payload(file, source, token);
            var script = file.Document.Scripts.FirstOrDefault(item => item.Id == entry.Id);
            return Copy(data, Stream.Null, token) == entry.Digest && (script is null ||
                script.TypeName == entry.Script?.TypeName && script.MenuPath == entry.Script?.MenuPath &&
                script.Kind == entry.Script?.Kind && script.Ports.SequenceEqual(entry.Script.Ports));
        }
    }

    internal Dictionary<Guid, string> Destinations(ProjectFile target, AssetImportItem[] items,
        IReadOnlyDictionary<Guid, AssetImportAction> choices, IReadOnlyDictionary<Guid, Guid> replacements)
    {
        var files = Manifest.Files.ToDictionary(file => file.Id);
        var existing = AssetDatabase.DescribeAssets(target.Document);
        var reserved = existing.Where(item => item.Path is not null).Select(item => item.Path!.Normalize())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var current = existing.ToDictionary(item => item.Id, item => item.Path);
        var folders = new Dictionary<string, string> { ["Assets"] = "Assets" };
        var paths = new Dictionary<Guid, string>();
        var listing = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var item in items.OrderBy(item => item.Path, StringComparer.Ordinal))
        {
            var action = choices.GetValueOrDefault(item.Id, AssetImportAction.Skip);
            if (!item.Actions.Contains(action))
            {
                throw Conflict(item.Path);
            }
            var folder = item.Kind == FOLDER;
            var file = files[item.Id];
            var parent = file.SubAsset is { } member
                ? paths.GetValueOrDefault(member.ParentId) ??
                    current.GetValueOrDefault(replacements.GetValueOrDefault(member.ParentId, member.ParentId)) ?? Parent(item.Path)
                : folders[Parent(item.Path)];
            // Renaming an incoming Editor directory to an adjacent sibling would turn tooling into runtime code.
            if (folder && item.Path.Equals(ScriptAsset.EDITOR_DIRECTORY, StringComparison.OrdinalIgnoreCase) &&
                existing.FirstOrDefault(entry => entry.Type == AssetType.Folder &&
                    string.Equals(entry.Path, item.Path, StringComparison.OrdinalIgnoreCase))?.Path is { } editor)
            {
                parent = editor;
            }
            var name = Path.GetFileName(item.Path);
            if (action == AssetImportAction.Copy && (file.Origin ?? file.Media?.Origin) is { } origin &&
                choices.GetValueOrDefault(origin.ParentId) != AssetImportAction.Copy &&
                replacements.GetValueOrDefault(origin.ParentId, origin.ParentId) == origin.ParentId)
            {
                // Copying a child alone must not create a second owner of the same (source, key) identity.
                var label = Path.GetFileName(origin.Name).Trim();
                if (label.Length == 0 || label.StartsWith('.') || label.Any(char.IsControl) ||
                    label.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0)
                {
                    label = item.Id.ToString("N");
                }
                var suffix = Path.GetExtension(item.Path);
                name = label.EndsWith(suffix, StringComparison.OrdinalIgnoreCase) ? label : label + suffix;
            }
            var path = action is AssetImportAction.Copy or AssetImportAction.Import
                ? AssetDisk.AvailablePath(target.DirectoryPath, parent, name, folder,
                    relative => reserved.Add(relative.Normalize()), listing)
                : current.GetValueOrDefault(item.Id) ?? item.Path;
            if (folder)
            {
                folders.Add(item.Path, path);
            }
            paths[item.Id] = path;
        }
        return paths;
    }
}
