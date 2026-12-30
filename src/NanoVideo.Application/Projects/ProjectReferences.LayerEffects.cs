using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static partial class ProjectReferences
{
    /// <summary>Count each public music input once. Check instance ports when changing songs or deleting controllers. Definition placeholders lie outside the timeline.</summary>
    public static IEnumerable<PropertyDriver> LayerControllers(GraphAsset graph, EffectInstance instance)
    {
        if (instance.RuntimeExpanded || graph.Definition is not { } definition)
        {
            yield break;
        }
        var drivers = definition.Components.SelectMany(component => component.Music.Values)
            .Concat(definition.Drivers.Values.SelectMany(items => items))
            .Concat(definition.Effects.SelectMany(effect => effect.Drivers.Values).SelectMany(items => items))
            .ToLookup(driver => driver.ControllerId);
        foreach (var port in definition.Ports.Where(port => port.Kind == LayerEffectPortKind.Music))
        {
            if (instance.Bindings.TryGetValue(port.Id.ToString("N"), out var source) && source != Guid.Empty &&
                drivers[port.Id].FirstOrDefault() is { } driver)
            {
                yield return driver with { Id = port.Id, ControllerId = source };
            }
        }
    }

    /// <summary>Project dependencies of an effect definition. Internal object and external port IDs resolve only after instantiation.</summary>
    public static IEnumerable<Guid> LayerDependencies(GraphAsset graph)
    {
        if (graph.Definition is not { } definition)
        {
            yield break;
        }
        var local = definition.Ports.Select(port => port.Id).Concat(definition.Components.Select(item => item.Id))
            .Concat(definition.Effects.Select(item => item.Id)).Append(definition.OwnerId).Append(Guid.Empty).ToHashSet();
        foreach (var component in definition.Components)
        {
            yield return component.ScriptId;
            foreach (var id in component.Objects.Values.Where(id => !local.Contains(id)))
            {
                yield return id;
            }
        }
        foreach (var effect in definition.Effects)
        {
            if (effect.Material is { } material)
            {
                yield return material.MaterialId;
                foreach (var id in material.Textures.Values.Where(id => !local.Contains(id)))
                {
                    yield return id;
                }
            }
            if (effect.UsesGraph)
            {
                yield return effect.GraphId;
            }
            foreach (var id in effect.BindingSources().Where(id => !local.Contains(id)))
            {
                yield return id;
            }
        }
    }

    internal static IEnumerable<MaterialInstance> LayerMaterials(ProjectDocument document, TimelineSequence sequence)
    {
        var graphs = document.Graphs.Where(graph => graph.Definition != null).ToDictionary(graph => graph.Id);
        foreach (var effect in Effects(sequence))
        {
            if (effect.Material is { } material)
            {
                yield return material;
            }
            if (effect.RuntimeExpanded || !graphs.TryGetValue(effect.GraphId, out var graph))
            {
                continue;
            }
            var slots = graph.Definition!.Ports.Where(port => port.Kind == LayerEffectPortKind.Texture)
                .ToDictionary(port => port.Id, port => effect.Bindings.GetValueOrDefault(port.Id.ToString("N")));
            foreach (var child in graph.Definition.Effects)
            {
                if (child.Material is { } instance)
                {
                    yield return instance.Copy(id => slots.GetValueOrDefault(id, id));
                }
            }
        }
    }
}
