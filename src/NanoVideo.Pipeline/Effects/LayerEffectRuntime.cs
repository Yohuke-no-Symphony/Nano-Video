using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

/// <summary>Expands processing steps only in runtime snapshots. Each internal ID combines the instance ID with a local ID from the definition.</summary>
public static class LayerEffectRuntime
{
    public static ProjectDocument Expand(ProjectDocument document)
    {
        var definitions = document.Graphs.Where(graph => graph.Definition != null).ToDictionary(graph => graph.Id);
        if (definitions.Count == 0)
        {
            return document;
        }
        var controllers = document.Sequence.Controllers.Select(item => item.Id).ToHashSet();
        var validated = new HashSet<Guid>();
        var known = document.Graphs.ToDictionary(graph => graph.Id);
        var sequence = ClipBindings.MapOwners(document.Sequence, item => item, clip =>
        {
            if (!clip.Effects.Any(item => item.Enabled && !item.RuntimeExpanded && definitions.ContainsKey(item.GraphId)))
            {
                return clip;
            }
            var components = clip.Components.ToList();
            var drivers = new Dictionary<string, PropertyDriver[]>(clip.Drivers);
            var effects = new List<EffectInstance>();
            var curves = clip.Curves.ToList();
            foreach (var instance in clip.Effects)
            {
                if (!instance.Enabled || instance.RuntimeExpanded || !definitions.TryGetValue(instance.GraphId, out var asset))
                {
                    effects.Add(instance);
                    continue;
                }
                if (validated.Add(asset.Id))
                {
                    asset.Definition!.Validate(asset, known);
                }
                effects.Add(instance with { RuntimeExpanded = true });
                ExpandInstance(document, asset, instance, clip, controllers, components, drivers, effects, curves);
            }
            return clip with { Effects = [.. effects], Components = [.. components], Drivers = drivers, Curves = [.. curves] };
        });
        return sequence == document.Sequence ? document : document with { Sequence = sequence };
    }

    private static void ExpandInstance(ProjectDocument document, GraphAsset asset, EffectInstance instance,
        Clip clip, HashSet<Guid> controllers,
        List<ScriptComponent> components, Dictionary<string, PropertyDriver[]> drivers,
        List<EffectInstance> effects, List<AnimationCurve> curves)
    {
        var definition = asset.Definition!;
        Guid Local(Guid id) => GraphReferences.InstanceId(instance.Id, id);
        var ids = definition.Components.Select(component => component.Id).Concat(definition.Effects.Select(item => item.Id))
            .ToDictionary(id => id, Local);
        ids.Add(definition.OwnerId, clip.Id);
        var inputs = definition.Ports.Where(port => port.Kind == LayerEffectPortKind.Value)
            .ToLookup(port => port.Target.ObjectId);
        foreach (var port in definition.Ports)
        {
            if (port.Kind == LayerEffectPortKind.Value)
            {
                if (!asset.Graph.Nodes.Any(node => node.Id == port.Id && GraphInputDefaults.TryGet(node, out _)))
                {
                    throw Missing(asset, port.Label);
                }
                continue;
            }
            var sources = instance.Sources(port.Id.ToString("N"));
            var valid = port.Kind switch
            {
                LayerEffectPortKind.Music => sources.Length == 1 && controllers.Contains(sources[0]),
                LayerEffectPortKind.Texture => sources.Length == 1 &&
                    EffectInputs.Accepts(document, AssetKind.Image, sources[0], false),
                LayerEffectPortKind.Audio => sources.All(id => EffectInputs.Accepts(document, AssetKind.Audio, id)),
                LayerEffectPortKind.Layer => sources.All(id => EffectInputs.Accepts(document, AssetKind.Image, id)),
                LayerEffectPortKind.Notes => sources.All(id => EffectInputs.Accepts(document, AssetKind.Midi, id)),
                _ => true
            };
            if (sources.Length == 0 || !valid)
            {
                throw Missing(asset, port.Label);
            }
            ids.Add(port.Id, sources[0]);
        }
        Guid Resolve(Guid id) => ids.GetValueOrDefault(id, id);

        var duration = instance.Duration ?? clip.Duration - instance.Start;
        PropertyDriver Driver(PropertyDriver item) => item with
        {
            Id = Local(item.Id),
            ControllerId = item.ControllerId is { } controller ? Resolve(controller) : null,
            Source = item.Source is { } source ? source with { ObjectId = Resolve(source.ObjectId) } : null
        };
        Dictionary<string, PropertyDriver[]> Steps(Dictionary<string, PropertyDriver[]> source) =>
            source.ToDictionary(pair => pair.Key, pair => pair.Value.Select(Driver).ToArray());

        foreach (var component in definition.Components)
        {
            var item = component with
            {
                Id = Resolve(component.Id),
                Objects = component.Objects.ToDictionary(pair => pair.Key, pair => Resolve(pair.Value)),
                Music = component.Music.ToDictionary(pair => pair.Key, pair => Driver(pair.Value)),
                EffectStart = instance.Start,
                EffectDuration = duration,
                PublishedInputs = inputs[component.Id].ToDictionary(port => port.Target.Property,
                    port => new PropertyReference(instance.Id, port.Id.ToString("N")))
            };
            components.Add(item);
        }

        var sharedSpace = LayerEffectRules.SharedSpace(definition.Effects);
        foreach (var effect in definition.Effects)
        {
            if (effect.Start >= duration)
            {
                continue;
            }
            var descriptor = ComponentCatalog.Get(effect.Role);
            if (descriptor.DisallowMultiple && (clip.Effects.Any(other => other.Role == effect.Role) ||
                effects.Any(other => other.Role == effect.Role)) ||
                !descriptor.Compatible(clip.Kind) && !effect.MissingDependency)
            {
                throw new InvalidDataException(LanguageCatalog.Format("LayerEffectInvalid",
                    $"{clip.Name} / {LanguageCatalog.Get(descriptor.LabelId)}"));
            }
            var steps = Steps(effect.Drivers);
            foreach (var port in inputs[effect.Id])
            {
                var key = port.Target.Property;
                var property = new PropertyReference(instance.Id, port.Id.ToString("N"));
                var value = new PropertyDriver(Local(port.Id), DriverOperation.Replace) { Source = property };
                steps[key] = [value, .. steps.GetValueOrDefault(key, [])];
            }
            var mapped = ClipBindings.Remap(effect, ids) with
            {
                Id = Resolve(effect.Id),
                Local = sharedSpace.HasValue && descriptor.CanChangeSpace ? instance.Local : effect.Local,
                Start = instance.Start + effect.Start,
                Duration = Math.Min(effect.Duration ?? duration, duration - effect.Start),
                Drivers = steps,
                Material = effect.Material?.Copy(Resolve)
            };
            foreach (var port in definition.Ports.Where(port => port.Target.ObjectId == effect.Id &&
                port.Kind is LayerEffectPortKind.Audio or LayerEffectPortKind.Notes or LayerEffectPortKind.Layer))
            {
                var key = port.Target.Property;
                var sources = instance.Sources(port.Id.ToString("N"));
                mapped = mapped.Bind(key, sources[0]);
                if (sources.Length > 1)
                {
                    mapped = mapped with
                    {
                        AdditionalBindings = new(mapped.AdditionalBindings) { [key] = sources[1..] }
                    };
                }
            }
            effects.Add(mapped);
        }

        foreach (var curve in definition.Curves)
        {
            if (curves.Any(item => item.Property == curve.Property))
            {
                throw new InvalidOperationException(LanguageCatalog.Format("EffectPortConflict", $"{clip.Name} / {curve.Property}"));
            }
            curves.Add(curve with
            {
                RuntimeInterval = new(instance.Start, instance.Start + duration),
                Keys = instance.Start == 0 ? curve.Keys :
                    curve.Keys.Select(key => key with { Time = key.Time + instance.Start }).ToArray()
            });
        }
        foreach (var (property, group) in Steps(definition.Drivers))
        {
            var start = instance.Start;
            var end = start + duration;
            var added = group.Select(item =>
            {
                var bypass = item.Bypass.Select(range => new DriverInterval(start + range.In, start + range.Out)).ToList();
                if (start > 0)
                {
                    bypass.Add(new(0, start));
                }
                if (end < clip.Duration)
                {
                    bypass.Add(new(end, clip.Duration));
                }
                return item with { Bypass = [.. bypass] };
            });
            drivers[property] = [.. drivers.GetValueOrDefault(property, []), .. added];
        }
    }

    private static InvalidDataException Missing(GraphAsset graph, string label) =>
        new(LanguageCatalog.Format("LayerEffectMissingInput", graph.Name, label));
}
