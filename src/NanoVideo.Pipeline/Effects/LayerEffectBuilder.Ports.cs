using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Localization;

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
        if (!value.IsValid)
        {
            return;
        }
        var title = label;
        for (var index = 2; nodes.Any(node => node.Label == title); index++)
        {
            title = $"{label} {index}";
        }
        var y = nodes.Where(node => node.Kind == "GraphInput").Select(node => node.Y).DefaultIfEmpty(0).Max() + 118;
        var input = value.Count switch
        {
            1 => Subgraphs.Port(true, title, "Number", 40, y, value.Scalar),
            2 => Subgraphs.Port(true, title, "Vector2", 40, y, value.Vector),
            _ => GraphModes.Input(title, $"Vector{value.Count}", 40, y) with
            {
                Settings = new() { ["Default"] = GraphInputDefaults.Format(value) }
            }
        };
        nodes.Add(input);
        ports.Add(new(input.Id, title, LayerEffectPortKind.Value, new(owner, key)));
    }

    private EffectInstance Effect(EffectInstance effect)
    {
        var item = effect with
        {
            Id = ids[effect.Id], Parameters = new(effect.Parameters), VectorParameters = new(effect.VectorParameters),
            ExtendedParameters = effect.ExtendedParameters is null ? null : new(effect.ExtendedParameters),
            Drivers = effect.Drivers.ToDictionary(pair => pair.Key,
                pair => pair.Value.Select(driver => Driver(driver, effect.Id, pair.Key)).ToArray()),
            Curves = effect.Curves.Select(curve => curve with { Keys = [.. curve.Keys] }).ToArray(),
            Bakes = PropertyBake.Copy(effect.Bakes),
            Bindings = [], AdditionalBindings = [], GroupOverrides = new(effect.GroupOverrides)
        };
        bool Animated(string property) => effect.Curves.Any(curve => curve.Property == property) ||
            effect.Bakes.ContainsKey(property);
        var descriptor = ComponentCatalog.Get(effect.Role);
        void Publish(string key, PropertyValue value, string label)
        {
            if (Animated(key) || !value.IsValid)
            {
                return;
            }
            var chosen = value.Count switch
            {
                1 => new PropertyValue(effect.Parameters.GetValueOrDefault(key, value.Scalar)),
                2 => new PropertyValue(effect.VectorParameters.GetValueOrDefault(key, value.Vector)),
                _ => effect.ExtendedParameters?.GetValueOrDefault(key, value) ?? value
            };
            Value(item.Id, key, chosen, label);
        }
        foreach (var parameter in descriptor.Parameters)
        {
            Publish(parameter.Key, parameter.Default,
                $"{LanguageCatalog.Get(descriptor.LabelId)} · {LanguageCatalog.Get(parameter.LabelId)}");
        }
        var processed = new HashSet<string>();
        if (effect.Material is { } material)
        {
            var resource = document.Resources.SingleOrDefault(asset => asset.Id == material.MaterialId && !asset.Missing)
                ?? throw Invalid(material.MaterialId.ToString("N"));
            var asset = JsonSerializer.Deserialize<MaterialAsset>(resource.Source)
                ?? throw Invalid(resource.Name);
            var parameters = new Dictionary<string, float[]>(asset.Values);
            if (asset.Passes.Length == 0 &&
                document.Graphs.FirstOrDefault(child => child.Id == asset.ShaderId && child.Kind == GraphKind.Shader) is { } shader)
            {
                foreach (var input in GraphBlackboard.Inputs(shader.Graph))
                {
                    if (GraphInputDefaults.TryGet(input, out var value))
                    {
                        parameters.TryAdd(ShaderGraphs.UniformName(input), value.ToFloats());
                    }
                }
            }
            var copy = material.Copy();
            foreach (var (key, texture) in material.Textures)
            {
                if (texture != Guid.Empty)
                {
                    copy.Textures[key] = External(LayerEffectPortKind.Texture, effect.Id, key, key, texture);
                }
            }
            item = item with { Material = copy };
            var keys = parameters.Keys.Concat(material.Values.Keys);
            if (!effect.UsesGraph)
            {
                keys = keys.Concat(effect.Parameters.Keys).Concat(effect.VectorParameters.Keys)
                    .Concat(effect.ExtendedParameters?.Keys.AsEnumerable() ?? []);
            }
            foreach (var key in keys.Distinct())
            {
                var data = material.Values.GetValueOrDefault(key) ?? parameters.GetValueOrDefault(key);
                if (Animated(key) || data is { Length: 0 or > 4 })
                {
                    continue;
                }
                var value = effect.Parameters.TryGetValue(key, out var number) ? new PropertyValue(number) :
                    effect.VectorParameters.TryGetValue(key, out var vector) ? new PropertyValue(vector) :
                    effect.ExtendedParameters?.TryGetValue(key, out var channels) == true ? channels : PropertyValue.From(data!);
                Value(item.Id, key, value, $"{resource.Name} · {key}");
            }
        }
        if (effect.UsesGraph)
        {
            var child = document.Graphs.FirstOrDefault(asset => asset.Id == effect.GraphId)
                ?? VfxPresets.All.FirstOrDefault(asset => asset.Id == effect.GraphId);
            if (child is null || child.Kind != descriptor.Graph || child.Definition != null || child.Id == graph.Id)
            {
                throw Invalid(child?.Name ?? effect.GraphId.ToString("N"));
            }
            foreach (var input in child.Graph.Nodes)
            {
                var key = input.Id.ToString("N");
                if (GraphInputDefaults.TryGet(input, out var value))
                {
                    Publish(key, value, $"{child.Name} · {input.Label}");
                }
                else if (input.Kind == "GraphInput" && input.Ports is [{ Type: "Texture2D" }])
                {
                    var uniform = ShaderGraphs.UniformName(input);
                    var texture = effect.Bindings.GetValueOrDefault(key,
                        effect.Bindings.GetValueOrDefault(uniform, input.AssetId ?? Guid.Empty));
                    if (texture != Guid.Empty)
                    {
                        item = item.Bind(key, External(LayerEffectPortKind.Texture, effect.Id, key, input.Label, texture));
                    }
                    else if (effect.Bindings.ContainsKey(key) || effect.Bindings.ContainsKey(uniform))
                    {
                        item = item.Bind(key, Guid.Empty);
                    }
                    processed.Add(key);
                    processed.Add(uniform);
                }
                else if (input.Kind is "OnBeat" or "OnMarker")
                {
                    var source = effect.Sources(key, input.AssetId);
                    var kind = input.Kind == "OnBeat" ? LayerEffectPortKind.Music : LayerEffectPortKind.Object;
                    if (source.Length == 1)
                    {
                        item = item.Bind(key, External(kind, effect.Id, key, input.Label, source[0]));
                        processed.Add(key);
                    }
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
