using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Graph;

public static partial class GraphInputReferences
{
    private static EffectInstance RemapInput(EffectInstance effect, Guid graphId, Guid inputId, Guid? replacement,
        string path, HashSet<string> paths)
    {
        if (effect.GraphId != graphId || !effect.OverridesInput(inputId))
        {
            return effect;
        }
        paths.Add(path);
        if (replacement is not { } to)
        {
            return effect;
        }
        if (effect.OverridesInput(to))
        {
            throw Conflict(path);
        }
        var old = inputId.ToString("N");
        var key = to.ToString("N");
        Dictionary<string, T> Rename<T>(Dictionary<string, T> source)
        {
            if (!source.ContainsKey(old) && !source.ContainsKey(inputId.ToString()))
            {
                return source;
            }
            return source.ToDictionary(item => item.Key == old || item.Key == inputId.ToString() ? key : item.Key,
                item => item.Value);
        }
        return effect with
        {
            Parameters = Rename(effect.Parameters),
            VectorParameters = Rename(effect.VectorParameters),
            ExtendedParameters = effect.ExtendedParameters is null ? null : Rename(effect.ExtendedParameters),
            Bindings = Rename(effect.Bindings),
            AdditionalBindings = Rename(effect.AdditionalBindings),
            Drivers = Rename(effect.Drivers),
            Curves = Map(effect.Curves, item => item.Property == old ? item with { Property = key } : item),
            Bakes = effect.Bakes.ContainsKey(old)
                ? PropertyBake.Copy(effect.Bakes, name => name == old ? key : name) : effect.Bakes
        };
    }

    private static GraphAsset Parent(GraphAsset asset, Guid graphId, Guid inputId, Guid? replacement, HashSet<string> paths)
    {
        var old = inputId.ToString("N");
        var next = replacement?.ToString("N") ?? old;
        var (x, y) = VectorPorts.Components("Subgraph", old);
        var (a, b) = VectorPorts.Components("Subgraph", next);
        bool Match(string id) => id == old || id == x || id == y;
        string Replace(string id) => id == old ? next : id == x ? a : id == y ? b : id;

        var definition = asset.Definition;
        if (definition != null)
        {
            var changed = Map(definition.Effects, instance =>
                RemapInput(instance, graphId, inputId, replacement, asset.Name, paths));
            var ports = Map(definition.Ports, port =>
            {
                if (asset.Id == graphId && port.Id == inputId)
                {
                    paths.Add($"{asset.Name} / {port.Label}");
                    if (replacement is { } id)
                    {
                        if (definition.Ports.Any(item => item.Id == id))
                        {
                            throw Conflict(asset.Name);
                        }
                        return port with { Id = id };
                    }
                }
                if (port.Target.Property == old && definition.Effects.Any(item =>
                    item.Id == port.Target.ObjectId && item.GraphId == graphId))
                {
                    paths.Add($"{asset.Name} / {port.Label}");
                    return replacement == null ? port : port with { Target = port.Target with { Property = next } };
                }
                return port;
            });
            if (changed != definition.Effects || ports != definition.Ports)
            {
                asset = asset with { Definition = definition with { Effects = changed, Ports = ports } };
            }
        }

        var graph = asset.Graph;
        var parents = graph.Nodes.Where(node => node.Kind == "Subgraph" && node.GraphId == graphId)
            .Select(node => node.Id).ToHashSet();
        if (parents.Count == 0)
        {
            return asset;
        }
        var nodes = Map(graph.Nodes, node =>
        {
            if (!parents.Contains(node.Id) || !node.Settings.Keys.Any(Match))
            {
                return node;
            }
            paths.Add($"{asset.Name} / {node.Label}");
            if (!replacement.HasValue)
            {
                return node;
            }
            if (node.Settings.Keys.Any(id => id == next || id == a || id == b))
            {
                throw Conflict(asset.Name);
            }
            return node with { Settings = node.Settings.ToDictionary(pair => Replace(pair.Key), pair => pair.Value) };
        });
        var wires = Map(graph.Connections, edge =>
        {
            if (parents.Contains(edge.From) && Match(edge.Output))
            {
                paths.Add($"{asset.Name} / {edge.From:N}");
                return replacement.HasValue ? edge with { Output = Replace(edge.Output) } : edge;
            }
            if (!parents.Contains(edge.To) || !Match(edge.Input))
            {
                return edge;
            }
            paths.Add($"{asset.Name} / {edge.To:N}");
            if (!replacement.HasValue)
            {
                return edge;
            }
            if (graph.Connections.Any(wire => wire.To == edge.To && wire.Input == Replace(edge.Input)))
            {
                throw Conflict(asset.Name);
            }
            return edge with { Input = Replace(edge.Input) };
        });
        return nodes == graph.Nodes && wires == graph.Connections ? asset :
            asset with { Graph = graph with { Nodes = nodes, Connections = wires } };
    }
}
