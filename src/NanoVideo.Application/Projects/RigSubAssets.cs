using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Groups a selection of standalone rig resources without changing their identities or writing files.</summary>
public static class RigSubAssets
{
    public static ProjectDocument UpdateMaskOwners(ProjectDocument document, Guid controllerId)
    {
        var controller = RigResources.Get<RigAnimator>(document, controllerId);
        var linked = controller.Layers.Select(layer => layer.MaskId).OfType<Guid>().ToHashSet();
        // Removing a reference can leave a previously shared mask with a single owner.
        var candidates = document.Resources.Where(r => !r.Missing && r.SubAsset is { } member &&
            (member.ParentId == controllerId || member.ParentId == controller.RigId || linked.Contains(r.Id)) &&
            RigResources.IsMask(r)).ToArray();
        if (candidates.Length == 0)
        {
            return document;
        }
        var owners = document.Resources.Where(r => !r.Missing && (RigResources.IsAnimator(r) || r.Id == controller.RigId))
            .ToDictionary(r => r.Id);
        var uses = MaskUsers(owners.Values);
        var occupied = document.Resources.Select(r => r.Path.Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var changes = new Dictionary<Guid, ProjectResource>();
        foreach (var mask in candidates)
        {
            var id = MaskOwner(mask, uses[mask.Id]);
            if (id == mask.SubAsset!.ParentId)
            {
                continue;
            }
            if (!owners.TryGetValue(id, out var owner))
            {
                throw AssetMetadata.Invalid(mask.Path);
            }
            var updated = SubAssetStorage.Attach(owner, mask);
            for (var n = 2; !occupied.Add(updated.Path.Normalize()); n++)
            {
                var name = $"{Path.GetFileNameWithoutExtension(mask.Name)} {n}{mask.Extension}";
                updated = SubAssetStorage.Attach(owner, mask with { SubAsset = null, Path = name });
            }
            changes.Add(mask.Id, updated);
        }
        return changes.Count == 0 ? document : document with
        {
            Resources = document.Resources.Select(r => changes.GetValueOrDefault(r.Id, r)).ToArray()
        };
    }

    private static ILookup<Guid, RigAnimator> MaskUsers(IEnumerable<ProjectResource> resources) =>
        resources.Where(r => RigResources.IsAnimator(r) && !r.Missing).Select(RigResources.Read<RigAnimator>)
            .SelectMany(c => c.Layers.Select(l => l.MaskId).OfType<Guid>().Distinct().Select(mask => (mask, c)))
            .ToLookup(pair => pair.mask, pair => pair.c);

    private static Guid MaskOwner(ProjectResource resource, IEnumerable<RigAnimator> references)
    {
        var mask = RigResources.Read<RigMask>(resource);
        var users = references.ToArray();
        if (users.Any(c => c.RigId != mask.RigId))
        {
            throw AssetMetadata.Invalid(resource.Path);
        }
        return users.Length == 1 ? users[0].Id : mask.RigId;
    }

    public static ProjectDocument Embed(ProjectDocument document, IReadOnlySet<Guid> selection)
    {
        var assets = document.Resources.ToDictionary(r => r.Id);
        var uses = MaskUsers(assets.Values);
        var paths = assets.Values.Select(r => r.Path.Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var result = document.Resources.ToArray();
        for (var i = 0; i < result.Length; i++)
        {
            var child = result[i];
            if (!selection.Contains(child.Id) || child.SubAsset is not null)
            {
                continue;
            }
            Guid owner;
            if (child.Extension == ".nvpose" || RigResources.IsAnimation(child))
            {
                var action = RigResources.Read<RigAnimation>(child);
                owner = action.RigId;
                if (child.Extension == ".nvpose")
                {
                    child = child with { Path = Path.ChangeExtension(child.Path, ".nvanim"), Source = RigResources.Write(action) };
                }
            }
            else if (RigResources.IsMask(child))
            {
                owner = MaskOwner(child, uses[child.Id]);
            }
            else
            {
                continue;
            }
            if (!selection.Contains(owner) || !assets.TryGetValue(owner, out var parent) || parent.Missing)
            {
                throw AssetMetadata.Invalid(child.Path);
            }
            var member = SubAssetStorage.Attach(parent, child);
            if (!paths.Add(member.Path.Normalize()))
            {
                throw AssetMetadata.Invalid(member.Path);
            }
            result[i] = member;
        }
        return document with { Resources = result };
    }
}
