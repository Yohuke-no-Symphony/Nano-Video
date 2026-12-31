using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

// Compatibility reader only. Authored assets have no parent relationship in the project model.
internal sealed record LegacyRigAssets(ProjectResource Parent, ProjectResource[] Files)
{
    private const string MEMBERS = "SubAssets";

    internal static LegacyRigAssets? Read(ProjectResource resource)
    {
        if (resource.Extension is not (".nvrig" or ".nvcontroller") ||
            !resource.Source.Contains(MEMBERS, StringComparison.Ordinal))
        {
            return null;
        }
        using var json = JsonDocument.Parse(resource.Source);
        var root = json.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(MEMBERS, out var members))
        {
            return null;
        }
        if (members.ValueKind != JsonValueKind.Array || root.EnumerateObject().Count(p => p.NameEquals(MEMBERS)) != 1)
        {
            throw AssetMetadata.Invalid(resource.Path);
        }
        var files = new List<ProjectResource>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in members.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("Id", out var key) ||
                key.ValueKind != JsonValueKind.String || !key.TryGetGuid(out var id) || id == Guid.Empty ||
                id == AssetFolders.Root || id == resource.Id ||
                !entry.TryGetProperty("Name", out var label) || label.ValueKind != JsonValueKind.String ||
                label.GetString() is not { } name || !names.Add(name.Normalize()) ||
                !entry.TryGetProperty("Content", out var content) || content.ValueKind != JsonValueKind.Object)
            {
                throw AssetMetadata.Invalid(resource.Path);
            }
            var file = new ProjectResource(id, name, content.GetRawText())
            {
                ImportProfile = entry.TryGetProperty("ImportProfile", out var profile) ? profile.Deserialize<ImportProfile>() : null
            };
            if (file.Extension is not (".nvanim" or ".nvasset") ||
                file.Extension == ".nvanim" && resource.Extension != ".nvrig" ||
                AssetDatabase.EmbeddedId(file.Extension, file.Source) is { } embedded && embedded != id)
            {
                throw AssetMetadata.Invalid(resource.Path);
            }
            files.Add(file);
        }
        // Older writers inserted this field first. Keep the rest byte-for-byte when possible.
        var start = resource.Source.IndexOf('{') + 1;
        var prefix = "\"SubAssets\":" + members.GetRawText() + ",";
        string source;
        if (resource.Source.AsSpan(start).StartsWith(prefix, StringComparison.Ordinal))
        {
            source = resource.Source.Remove(start, prefix.Length);
        }
        else
        {
            var body = JsonNode.Parse(resource.Source)!.AsObject();
            body.Remove(MEMBERS);
            source = body.ToJsonString();
        }
        return new(resource with { Source = source }, [.. files]);
    }

    internal static ProjectFile Expand(ProjectFile file)
    {
        var document = file.Document;
        var groups = document.Resources.Where(r => !r.Missing && r.Origin is null)
            .Select(Read).OfType<LegacyRigAssets>().ToArray();
        if (groups.Length == 0)
        {
            return file.PendingRigFiles is null ? file : file with { Document = AssetFolders.IncludePaths(document) };
        }
        var updated = document.Resources.ToDictionary(r => r.Id);
        var reserved = updated.Values.Select(r => r.Path.Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var pending = file.PendingRigFiles?.ToDictionary() ?? [];
        foreach (var group in groups)
        {
            updated[group.Parent.Id] = group.Parent;
            var owner = Owner(group.Parent, updated);
            foreach (var child in group.Files)
            {
                var path = RigAssetPaths.Unique(document, owner, child.Name, file.DirectoryPath, reserved);
                var resource = child with { Path = path };
                if (!updated.TryAdd(child.Id, resource))
                {
                    throw AssetMetadata.Invalid(group.Parent.Path);
                }
                pending.Add(child.Id, resource);
            }
        }
        var expanded = AssetFolders.IncludePaths(document with { Resources = [.. updated.Values] });
        AssetDatabase.ValidateIndex(file with { Document = expanded });
        return file with { Document = expanded, PendingRigFiles = pending };
    }

    internal static ProjectResource Owner(ProjectResource parent, IReadOnlyDictionary<Guid, ProjectResource> resources)
    {
        if (parent.Extension == ".nvrig")
        {
            return parent;
        }
        var rig = RigResources.Read<RigAnimator>(parent).RigId;
        return resources.TryGetValue(rig, out var owner) && owner.Extension == ".nvrig"
            ? owner : new(rig, Path.ChangeExtension(parent.Path, ".nvrig"));
    }

    // Old backup and version documents serialized children as resources below the parent filename.
    internal static ProjectDocument Restore(ProjectDocument document)
    {
        var parents = document.Resources.Where(r => r.Extension is ".nvrig" or ".nvcontroller").ToDictionary(r => r.Path);
        if (parents.Count == 0)
        {
            return document;
        }
        ProjectResource[]? updated = null;
        Dictionary<Guid, ProjectResource>? byId = null;
        HashSet<string>? reserved = null;
        for (var i = 0; i < document.Resources.Length; i++)
        {
            var item = document.Resources[i];
            if (item.Extension is not (".nvanim" or ".nvasset") ||
                !parents.TryGetValue(Path.GetDirectoryName(item.Path)!.Replace('\\', '/'), out var parent))
            {
                continue;
            }
            updated ??= document.Resources.ToArray();
            byId ??= document.Resources.ToDictionary(r => r.Id);
            reserved ??= document.Resources.Select(r => r.Path.Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var path = RigAssetPaths.Unique(document, Owner(parent, byId), item.Name, null, reserved);
            updated[i] = item with { Path = path, Revision = null };
        }
        return updated is null ? document : AssetFolders.IncludePaths(document with { Resources = updated });
    }
}
