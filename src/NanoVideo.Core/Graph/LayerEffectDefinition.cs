using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Core.Graph;

/// <summary>可复用的处理步骤。OwnerId 指向应用时的图层，定义不持有试调图层或原始素材。</summary>
public sealed record LayerEffectDefinition(Guid OwnerId)
{
    public ScriptComponent[] Components { get; init; } = [];
    public Dictionary<string, PropertyDriver[]> Drivers { get; init; } = [];
    public AnimationCurve[] Curves { get; init; } = [];
    public EffectInstance[] Effects { get; init; } = [];
    public LayerEffectPort[] Ports { get; init; } = [];

    /// <summary>同空间的子效果可随实例切换空间。混合空间保持原来的变换顺序。</summary>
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

    /// <summary>检查定义本身的局部地址及端口。工程外部的素材与控制器留到放置实例时检查。</summary>
    public void Validate(GraphAsset asset, IReadOnlyDictionary<Guid, GraphAsset> graphs)
    {
        InvalidDataException Invalid(string detail) =>
            new(LanguageCatalog.Format("LayerEffectInvalid", $"{asset.Name} / {detail}"));
        if (asset.Kind != GraphKind.Filter || OwnerId == Guid.Empty || Components == null || Effects == null ||
            Ports == null || Drivers == null || Curves == null || Components.Any(item => item == null) ||
            Effects.Any(item => item == null) || Ports.Any(item => item == null) || Curves.Any(item => item == null))
        {
            throw Invalid(asset.Name);
        }
        var objects = Components.Select(component => component.Id).Concat(Effects.Select(effect => effect.Id))
            .Append(OwnerId).ToHashSet();
        if (objects.Count != Components.Length + Effects.Length + 1 || objects.Contains(Guid.Empty))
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
        foreach (var port in Ports)
        {
            if (!Enum.IsDefined(port.Kind) || port.Id == Guid.Empty || !published.Add(port.Id) || objects.Contains(port.Id) ||
                !objects.Contains(port.Target.ObjectId) || string.IsNullOrWhiteSpace(port.Target.Property) ||
                string.IsNullOrWhiteSpace(port.Label))
            {
                throw Invalid(port.Label);
            }
            if (port.Kind == LayerEffectPortKind.Value)
            {
                if (port.Target.ObjectId == OwnerId || !targets.Add(port.Target) ||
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
        foreach (var effect in Effects)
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
