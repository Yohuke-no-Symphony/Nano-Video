using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Core.Graph;

public static class LayerEffectRules
{
    /// <summary>Child effects in the same space can follow an instance across spaces. Mixed spaces retain their original transform order.</summary>
    public static bool? SharedSpace(IEnumerable<EffectInstance> effects)
    {
        bool? local = null;
        foreach (var effect in effects.Where(item => ComponentCatalog.Get(item.Role).CanChangeSpace))
        {
            if (local.HasValue && local != effect.Local)
            {
                return null;
            }
            local = effect.Local;
        }
        return local;
    }

    /// <summary>Checks local addresses and ports in the definition. Defers checks for externally supplied assets and controllers until instance placement.</summary>
    public static void Validate(this LayerEffectDefinition definition, GraphAsset asset, IReadOnlyDictionary<Guid, GraphAsset> graphs)
    {
        var (ownerId, components, effects, ports) = (definition.OwnerId, definition.Components, definition.Effects, definition.Ports);
        InvalidDataException Invalid(string detail) =>
            new(LanguageCatalog.Format("LayerEffectInvalid", $"{asset.Name} / {detail}"));
        if (asset.Kind != GraphKind.Filter || ownerId == Guid.Empty || components == null || effects == null ||
            ports == null || definition.Drivers == null || definition.Curves == null || components.Any(item => item == null) ||
            effects.Any(item => item == null) || ports.Any(item => item == null) || definition.Curves.Any(item => item == null))
        {
            throw Invalid(asset.Name);
        }
        var objects = components.Select(component => component.Id).Concat(effects.Select(effect => effect.Id))
            .Append(ownerId).ToHashSet();
        if (objects.Count != components.Length + effects.Length + 1 || objects.Contains(Guid.Empty))
        {
            throw Invalid(asset.Name);
        }
        var ids = asset.Graph.Nodes.ToLookup(node => node.Id);
        if (ids.Count != asset.Graph.Nodes.Length || ids.Contains(Guid.Empty) ||
            asset.Graph.Nodes.Count(node => node.Kind == "GraphOutput") != 1)
        {
            throw Invalid(asset.Name);
        }
        var published = new HashSet<Guid>();
        var targets = new HashSet<PropertyReference>();
        foreach (var port in ports)
        {
            if (!Enum.IsDefined(port.Kind) || port.Id == Guid.Empty || !published.Add(port.Id) || objects.Contains(port.Id) ||
                !objects.Contains(port.Target.ObjectId) || string.IsNullOrWhiteSpace(port.Target.Property) ||
                string.IsNullOrWhiteSpace(port.Label))
            {
                throw Invalid(port.Label);
            }
            if (port.Kind == LayerEffectPortKind.Value)
            {
                if (port.Target.ObjectId == ownerId || !targets.Add(port.Target) ||
                    ids[port.Id].SingleOrDefault() is not { } node || !GraphInputDefaults.TryGet(node, out _))
                {
                    throw Invalid(port.Label);
                }
            }
            else if (ids.Contains(port.Id))
            {
                throw Invalid(port.Label);
            }
        }
        var unique = new HashSet<EffectRole>();
        foreach (var effect in effects)
        {
            if (!Enum.IsDefined(effect.Role) || effect.Stage == ComponentStage.Transition)
            {
                throw Invalid(effect.Role.ToString());
            }
            var descriptor = ComponentCatalog.Get(effect.Role);
            if (descriptor.DisallowMultiple && !unique.Add(effect.Role) || effect.Material is not null &&
                effect.Role is not (EffectRole.Graph or EffectRole.ContentMaterial or EffectRole.MaterialEffect or EffectRole.VisualEffect))
            {
                throw Invalid(effect.Role.ToString());
            }
            if (effect.GraphId == Guid.Empty)
            {
                continue;
            }
            if (!effect.UsesGraph || descriptor.Graph is null || effect.GraphId == asset.Id ||
                graphs.TryGetValue(effect.GraphId, out var child) && (child.Kind != descriptor.Graph || child.Definition != null))
            {
                throw Invalid(effect.GraphId.ToString("N"));
            }
        }
    }
}
