using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>Blackboard ports use declaration IDs. Before deletion or type changes, check the timeline being edited, other works, exposed properties and parent graphs.</summary>
public static partial class GraphInputReferences
{
    /// <summary>Lists instances referencing this graph directly or through subgraphs and reusable effects, including those inheriting defaults.</summary>
    public static string[] InstancePaths(ProjectDocument document, Guid graphId)
    {
        var parents = document.Graphs.SelectMany(graph => graph.Graph.Nodes
            .Where(node => node.Kind == "Subgraph" && node.GraphId.HasValue).Select(node => node.GraphId!.Value)
            .Concat((graph.Definition?.Effects ?? []).Where(effect => effect.UsesGraph).Select(effect => effect.GraphId))
            .Select(child => (Child: child, Parent: graph.Id))).ToLookup(item => item.Child, item => item.Parent);
        var affected = new HashSet<Guid> { graphId };
        var pending = new Queue<Guid>([graphId]);
        while (pending.TryDequeue(out var id))
        {
            foreach (var parent in parents[id].Where(affected.Add))
            {
                pending.Enqueue(parent);
            }
        }
        var names = document.Graphs.ToDictionary(graph => graph.Id, graph => graph.Name);
        var result = new List<string>();
        var timelines = document.Timelines.Where(item => item.Id != document.TimelineId)
            .Select(item => (item.Name, item.Sequence)).Prepend((document.TimelineName, document.Sequence));
        foreach (var (name, sequence) in timelines)
        {
            foreach (var track in sequence.Tracks)
            {
                foreach (var instance in Instances(track).Where(effect => affected.Contains(effect.GraphId)))
                {
                    var clip = track.Clips.FirstOrDefault(item => item.Generator?.Id == instance.Id ||
                        item.Effects.Any(effect => effect.Id == instance.Id));
                    var path = clip == null ? $"{name} / {track.Name}" : $"{name} / {track.Name} / {clip.Name}";
                    result.Add($"{path} · {names.GetValueOrDefault(instance.GraphId)}");
                }
            }
        }
        return [.. result];
    }

    public static string[] Inspect(ProjectDocument document, Guid graphId, Guid inputId)
    {
        var paths = new HashSet<string>();
        _ = Rewrite(document, graphId, inputId, null, paths);
        return [.. paths.Order(StringComparer.Ordinal)];
    }

    public static void CheckRemoved(ProjectDocument document, Guid graphId, NodeGraph graph)
    {
        var source = document.Graphs.Single(asset => asset.Id == graphId);
        static IEnumerable<VisualNode> Ports(NodeGraph value) => GraphBlackboard.Inputs(value)
            .Concat(value.Nodes.Where(node => node.Kind == "GraphOutput"));
        var retained = Ports(graph).ToLookup(node => node.Id);
        foreach (var input in Ports(source.Graph))
        {
            if (retained[input.Id].ToArray() is [var same] && same.Kind == input.Kind &&
                same.Ports.FirstOrDefault()?.Type == input.Ports.FirstOrDefault()?.Type)
            {
                continue;
            }
            var paths = Inspect(document, graphId, input.Id);
            if (paths.Length > 0)
            {
                throw new InvalidOperationException(LanguageCatalog.Format("BlackboardInUse", input.Label)
                    + Environment.NewLine + string.Join(Environment.NewLine, paths));
            }
        }
    }

    public static ProjectDocument Rebind(ProjectDocument document, Guid graphId, Guid inputId, Guid replacement)
    {
        var source = document.Graphs.Single(asset => asset.Id == graphId);
        var inputs = GraphBlackboard.Inputs(source.Graph).Concat(source.Graph.Nodes.Where(node => node.Kind == "GraphOutput"))
            .ToDictionary(item => item.Id);
        if (inputId == replacement || !inputs.TryGetValue(inputId, out var old) ||
            !inputs.TryGetValue(replacement, out var next) || old.Kind != next.Kind ||
            old.Ports.Length != 1 || next.Ports.Length != 1 ||
            old.Ports[0].Type != next.Ports[0].Type)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        return Rewrite(document, graphId, inputId, replacement, []);
    }

    private static ProjectDocument Rewrite(ProjectDocument document, Guid graphId, Guid inputId, Guid? replacement,
        HashSet<string> paths)
    {
        var old = inputId.ToString("N");
        var target = replacement?.ToString("N") ?? old;
        var timelines = document.Timelines.ToDictionary(t => t.Id, t => t.Sequence);
        timelines[document.TimelineId] = document.Sequence;

        var effects = timelines.ToDictionary(pair => pair.Key, pair =>
            pair.Value.Tracks.SelectMany(Instances).Where(effect => effect.GraphId == graphId)
                .Select(effect => effect.Id).ToHashSet());
        bool Matches(Guid timeline, PropertyReference reference) =>
            reference.Property == old && effects.TryGetValue(timeline, out var ids) && ids.Contains(reference.ObjectId);

        Guid Resolve(Guid timeline, CompositionAddress address)
        {
            foreach (var node in address.InstancePath)
            {
                if (!timelines.TryGetValue(timeline, out var sequence) ||
                    sequence.Tracks.SelectMany(t => t.Clips).FirstOrDefault(clip => clip.Id == node)?.CompositionId is not { } child)
                {
                    return Guid.Empty;
                }
                timeline = child;
            }
            return timeline;
        }

        TimelineSequence Sequence(Guid timeline, string name, TimelineSequence sequence)
        {
            PropertyReference Address(Guid scope, PropertyReference reference, string path)
            {
                if (!Matches(scope, reference))
                {
                    return reference;
                }
                paths.Add(path);
                return reference with { Property = target };
            }
            CompositionAddress Public(Guid scope, CompositionAddress address, string path)
            {
                var next = Address(Resolve(scope, address), address.Target, path);
                return next == address.Target ? address : address with { Target = next };
            }
            PropertyDriver[] Drivers(Guid scope, PropertyDriver[] source, string path) =>
                Map(source, driver =>
                {
                    if (driver.ControllerId is { } controller && driver.Output == old &&
                        effects.TryGetValue(scope, out var instances) && instances.Contains(controller))
                    {
                        paths.Add(path);
                        return replacement.HasValue ? driver with { Output = target } : driver;
                    }
                    return driver.Source is { } reference && Matches(scope, reference)
                        ? driver with { Source = Address(scope, reference, path) } : driver;
                });

            Dictionary<string, PropertyDriver[]> Redirect(Dictionary<string, PropertyDriver[]> source, string path)
            {
                Dictionary<string, PropertyDriver[]>? copy = null;
                foreach (var (key, group) in source)
                {
                    var next = Drivers(timeline, group, path + " / " + key);
                    if (next != group)
                    {
                        copy ??= new(source);
                        copy[key] = next;
                    }
                }
                return copy ?? source;
            }
            var owners = new Dictionary<Guid, string>();
            foreach (var track in sequence.Tracks)
            {
                foreach (var effect in Instances(track))
                {
                    var clip = track.Clips.FirstOrDefault(item => item.Generator == effect || item.Effects.Contains(effect));
                    owners[effect.Id] = $"{name} / {track.Name} / {clip?.Name ?? track.Name} / {effect.Id:N}";
                }
            }
            EffectInstance Effect(EffectInstance effect)
            {
                var path = owners[effect.Id];
                var drivers = Redirect(effect.Drivers, path);
                return RemapInput(drivers == effect.Drivers ? effect : effect with { Drivers = drivers },
                    graphId, inputId, replacement, path, paths);
            }
            Clip Layer(Clip clip)
            {
                var path = $"{name} / {clip.Name}";
                var drivers = Redirect(clip.Drivers, path);
                var overrides = clip.CompositionId is not { } child ? clip.PropertyOverrides :
                    Map(clip.PropertyOverrides, item =>
                    {
                        var scope = Resolve(child, item.Address);
                        var address = Public(child, item.Address, path);
                        var edited = item with
                        {
                            Address = address,
                            Drivers = item.Drivers == null ? null : Drivers(scope, item.Drivers, path),
                            EditedDrivers = Drivers(scope, item.EditedDrivers, path),
                            LocalDrivers = Drivers(scope, item.LocalDrivers, path)
                        };
                        return edited == item ? item : edited;
                    });
                if (overrides != clip.PropertyOverrides && overrides.Select(item => item.Address).Distinct().Count() != overrides.Length)
                {
                    throw Conflict(path);
                }
                return drivers == clip.Drivers && overrides == clip.PropertyOverrides
                    ? clip : clip with { Drivers = drivers, PropertyOverrides = overrides };
            }
            Track Owner(Track track)
            {
                var drivers = Redirect(track.Drivers, $"{name} / {track.Name}");
                return drivers == track.Drivers ? track : track with { Drivers = drivers };
            }
            var result = ClipBindings.MapOwners(sequence, Effect, Layer, Owner);
            var parameters = Map(sequence.Parameters, item =>
            {
                var address = Public(timeline, item.Address, $"{name} / {item.Name}");
                return address == item.Address ? item : item with { Address = address };
            });
            if (!replacement.HasValue)
            {
                return sequence;
            }
            foreach (var (prior, updated) in sequence.Tracks.Zip(result.Tracks))
            {
                if (prior != updated && sequence.Hierarchy(prior).Any(parent => parent.Locked))
                {
                    throw new InvalidOperationException($"{name} / {prior.Name} · {LanguageCatalog.Get("SequenceTrackLocked")}");
                }
            }
            return parameters == result.Parameters ? result : result with { Parameters = parameters };
        }

        var current = Sequence(document.TimelineId, document.TimelineName, document.Sequence);
        var others = Map(document.Timelines, timeline =>
        {
            if (timeline.Id == document.TimelineId)
            {
                return timeline;
            }
            var next = Sequence(timeline.Id, timeline.Name, timeline.Sequence);
            return next == timeline.Sequence ? timeline : timeline with { Sequence = next };
        });
        var graphs = Map(document.Graphs, asset => Parent(asset, graphId, inputId, replacement, paths));
        return current == document.Sequence && others == document.Timelines && graphs == document.Graphs
            ? document : document with { Sequence = current, Timelines = others, Graphs = graphs };
    }

    private static IEnumerable<EffectInstance> Instances(Track track) => track.Effects
        .Concat(track.Clips.SelectMany(clip => clip.Generator is null ? clip.Effects : clip.Effects.Append(clip.Generator)))
        .Concat(track.Transitions.Select(transition => transition.Effect));

    private static T[] Map<T>(T[] source, Func<T, T> update) where T : class
    {
        T[]? result = null;
        for (var i = 0; i < source.Length; i++)
        {
            var next = update(source[i]);
            if (!ReferenceEquals(next, source[i]))
            {
                result ??= [.. source];
                result[i] = next;
            }
        }
        return result ?? source;
    }

    private static InvalidOperationException Conflict(string path) =>
        new(LanguageCatalog.Format("EffectPortConflict", path));
}
