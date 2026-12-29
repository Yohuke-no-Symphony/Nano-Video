using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Pipeline;

public sealed partial class LayerEffectBuilder
{
    private Guid External(LayerEffectPortKind kind, Guid owner, string key, string label, Guid id)
    {
        if (kind == LayerEffectPortKind.Music && external.TryGetValue((kind, id), out var existing))
        {
            return existing;
        }
        var port = new LayerEffectPort(Guid.NewGuid(), label, kind, new(ids[owner], key));
        ports.Add(port);
        external[(kind, id)] = port.Id;
        instance = instance.Bind(port.Id.ToString("N"), id);
        return port.Id;
    }

    private void Value(Guid owner, string key, PropertyValue value, string label)
    {
        if (value.Count is not (1 or 2) || !value.IsValid)
        {
            return;
        }
        var title = label;
        for (var index = 2; nodes.Any(node => node.Label == title); index++)
        {
            title = $"{label} {index}";
        }
        var y = nodes.Where(node => node.Kind == "GraphInput").Select(node => node.Y).DefaultIfEmpty(0).Max() + 118;
        var input = value.Count == 1 ? Subgraphs.Port(true, title, "Number", 40, y, value.Scalar) :
            Subgraphs.Port(true, title, "Vector2", 40, y, value.Vector);
        nodes.Add(input);
        ports.Add(new(input.Id, title, LayerEffectPortKind.Value, new(owner, key)));
    }

    private EffectInstance Effect(EffectInstance effect)
    {
        var item = effect with
        {
            Id = ids[effect.Id], Parameters = new(effect.Parameters), VectorParameters = new(effect.VectorParameters),
            Drivers = effect.Drivers.ToDictionary(pair => pair.Key,
                pair => pair.Value.Select(driver => Driver(driver, effect.Id, pair.Key)).ToArray()),
            Curves = effect.Curves.Select(curve => curve with { Keys = [.. curve.Keys] }).ToArray(),
            Bakes = PropertyBake.Copy(effect.Bakes),
            Bindings = [], AdditionalBindings = [], GroupOverrides = new(effect.GroupOverrides)
        };
        bool Animated(string property) => effect.Curves.Any(curve => curve.Property == property) ||
            effect.Bakes.ContainsKey(property);
        var processed = new HashSet<string>();
        if (effect.Material is { } material)
        {
            var resource = document.Resources.SingleOrDefault(asset => asset.Id == material.MaterialId && !asset.Missing)
                ?? throw Invalid(material.MaterialId.ToString("N"));
            var parameters = JsonSerializer.Deserialize<MaterialAsset>(resource.Source)?.Values
                ?? throw Invalid(resource.Name);
            var copy = material.Copy();
            foreach (var (key, texture) in material.Textures)
            {
                copy.Textures[key] = External(LayerEffectPortKind.Texture, effect.Id, key, key, texture);
            }
            item = item with { Material = copy };
            foreach (var key in parameters.Keys.Concat(material.Values.Keys).Concat(effect.Parameters.Keys)
                .Concat(effect.VectorParameters.Keys).Distinct())
            {
                var data = material.Values.GetValueOrDefault(key) ?? parameters.GetValueOrDefault(key);
                if (Animated(key) || data is { Length: > 2 })
                {
                    continue;
                }
                var value = effect.Parameters.TryGetValue(key, out var number) ? new PropertyValue(number) :
                    effect.VectorParameters.TryGetValue(key, out var vector) ? new PropertyValue(vector) :
                    PropertyValue.From(data!);
                Value(item.Id, key, value, $"{resource.Name} · {key}");
            }
        }
        else
        {
            var child = document.Graphs.FirstOrDefault(asset => asset.Id == effect.GraphId);
            if (child is not { Kind: GraphKind.Filter, Definition: null } || child.Id == graph.Id)
            {
                throw Invalid(child?.Name ?? effect.GraphId.ToString("N"));
            }
            foreach (var input in child.Graph.Nodes)
            {
                var key = input.Id.ToString("N");
                if (GraphInputDefaults.TryGet(input, out var value) && !Animated(key))
                {
                    value = value.Count == 1 ? new PropertyValue(effect.Parameters.GetValueOrDefault(key, value.Scalar)) :
                        new PropertyValue(effect.VectorParameters.GetValueOrDefault(key, value.Vector));
                    Value(item.Id, key, value, $"{child.Name} · {input.Label}");
                }
                else if (SourceResolver.InputKind(input) is { } sourceKind)
                {
                    var sources = SourceResolver.Resolve(effect, input);
                    processed.Add(key);
                    processed.Add(input.Id.ToString());
                    if (sources.Length == 0)
                    {
                        item = item.Bind(key, Guid.Empty);
                        continue;
                    }
                    var kind = sourceKind switch
                    {
                        AssetKind.Audio => LayerEffectPortKind.Audio,
                        AssetKind.Midi => LayerEffectPortKind.Notes,
                        _ => LayerEffectPortKind.Layer
                    };
                    if (sources.Length == 1 && ids.TryGetValue(sources[0], out var self))
                    {
                        item = item.Bind(key, self);
                        continue;
                    }
                    var port = External(kind, effect.Id, key, input.Label, sources[0]);
                    item = item.Bind(key, port);
                    if (sources.Length > 1)
                    {
                        instance = instance with
                        {
                            AdditionalBindings = new(instance.AdditionalBindings) { [port.ToString("N")] = sources[1..] }
                        };
                    }
                }
            }
        }
        foreach (var (key, id) in effect.Bindings.Where(pair => !processed.Contains(pair.Key)))
        {
            item = item.Bind(key, Object(effect.Id, key, id));
            if (effect.AdditionalBindings.TryGetValue(key, out var more))
            {
                item = item with
                {
                    AdditionalBindings = new(item.AdditionalBindings)
                    {
                        [key] = more.Select(sourceId => Object(effect.Id, key, sourceId)).ToArray()
                    }
                };
            }
        }
        return item;
    }
}
