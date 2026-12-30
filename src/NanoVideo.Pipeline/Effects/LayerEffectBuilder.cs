using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Localization;
using NanoVideo.Scripting;

namespace NanoVideo.Pipeline;

/// <summary>Separates processing steps from the target layer. Copies components, graph instances and drivers into the definition and converts cross-layer references into instance inputs.</summary>
public sealed partial class LayerEffectBuilder
{
    private readonly ProjectDocument document;
    private readonly GraphAsset graph;
    private readonly Clip source;
    private readonly LayerEffectSelection selection;
    private readonly IReadOnlyDictionary<Guid, ComponentSchema>? schemas;
    private readonly Dictionary<Guid, Guid> ids = [];
    private readonly List<LayerEffectPort> ports = [];
    private readonly List<VisualNode> nodes = [];
    private readonly Dictionary<(LayerEffectPortKind Kind, Guid Source), Guid> external = [];
    private EffectInstance instance;

    private LayerEffectBuilder(ProjectDocument document, GraphAsset asset, Clip source,
        LayerEffectSelection selection, IReadOnlyDictionary<Guid, ComponentSchema>? schemas)
    {
        this.document = document;
        this.source = source;
        this.selection = selection;
        this.schemas = schemas;
        graph = asset;
        instance = new(Guid.NewGuid(), asset.Id);
        nodes.AddRange(asset.Graph.Nodes);
        foreach (var id in selection.Effects.Concat(selection.Components).Append(source.Id))
        {
            ids.Add(id, Guid.NewGuid());
        }
    }

    public static LayerEffectPlan Extract(ProjectDocument document, Guid clipId, GraphAsset asset,
        LayerEffectSelection selection, IReadOnlyDictionary<Guid, ComponentSchema>? schemas = null)
    {
        var source = document.Sequence.Tracks.SelectMany(track => track.Clips).Single(item => item.Id == clipId);
        if (selection.Empty || document.Graphs.Any(item => item.Id == asset.Id))
        {
            throw Invalid(asset.Name);
        }
        return Compose(document, asset, source, selection, schemas);
    }

    public static LayerEffectPlan Compose(ProjectDocument document, GraphAsset asset, Clip source,
        LayerEffectSelection selection, IReadOnlyDictionary<Guid, ComponentSchema>? schemas = null)
    {
        if (asset.Kind != GraphKind.Filter || !source.HasPicture || asset.Definition != null ||
            selection.Curves.Contains(nameof(Clip.Volume)) || selection.Drivers.Contains(nameof(Clip.Volume)))
        {
            throw Invalid(asset.Name);
        }
        if (selection.Empty)
        {
            _ = EffectGraphs.Compile<object>(asset, document.Graphs);
            return new(document, asset, new(Guid.NewGuid(), asset.Id), source, selection);
        }
        var builder = new LayerEffectBuilder(document, asset, source, selection, schemas);
        return builder.Build();
    }

    private LayerEffectPlan Build()
    {
        var chosenEffects = source.Effects.Where(item => selection.Effects.Contains(item.Id)).ToArray();
        var chosenComponents = source.Components.Where(item => selection.Components.Contains(item.Id)).ToArray();
        var chosenCurves = source.Curves.Where(curve => selection.Curves.Contains(curve.Property)).ToArray();
        if (chosenEffects.Length != selection.Effects.Length || chosenComponents.Length != selection.Components.Length ||
            chosenCurves.Length != selection.Curves.Length || selection.Drivers.Any(key => !source.Drivers.ContainsKey(key)))
        {
            throw Invalid(source.Name);
        }
        if (chosenEffects.Length > 0)
        {
            if (chosenEffects.Any(item => item.Stage == ComponentStage.Transition))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("LayerEffectTransition"));
            }
            var chain = source.Effects.Where(item => item.Stage != ComponentStage.Transition).ToArray();
            var first = Array.IndexOf(chain, chosenEffects[0]);
            if (!chain.Skip(first).Take(chosenEffects.Length).SequenceEqual(chosenEffects))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("LayerEffectOrder"));
            }
            instance = instance with { Local = LayerEffectRules.SharedSpace(chosenEffects) == true };
        }
        var definition = new LayerEffectDefinition(ids[source.Id])
        {
            Components = chosenComponents.Select(Component).ToArray(),
            Drivers = selection.Drivers.ToDictionary(property => property,
                property => source.Drivers[property].Select(item => Driver(item, source.Id, property)).ToArray()),
            Curves = chosenCurves.Select(curve => curve with { Keys = [.. curve.Keys] }).ToArray(),
            Effects = chosenEffects.Select(Effect).ToArray(),
            Ports = [.. ports]
        };
        var asset = graph with { Graph = graph.Graph with { Nodes = [.. nodes] }, Definition = definition };
        definition.Validate(asset, document.Graphs.ToDictionary(item => item.Id));
        _ = EffectGraphs.Compile<object>(asset, document.Graphs);
        return new(document, asset, instance, source, selection);
    }

    private ScriptComponent Component(ScriptComponent component)
    {
        var schema = schemas?.GetValueOrDefault(component.ScriptId);
        var script = document.Scripts.SingleOrDefault(item => item.Id == component.ScriptId)
            ?? throw Invalid(component.ScriptId.ToString("N"));
        var item = component with
        {
            Id = ids[component.Id],
            Parameters = new(component.Parameters),
            Series = component.Series.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()),
            Curves = component.Curves.Select(curve => curve with { Keys = [.. curve.Keys] }).ToArray(),
            Objects = component.Objects.ToDictionary(pair => pair.Key, pair => Object(component.Id, pair.Key, pair.Value)),
            Music = component.Music.ToDictionary(pair => pair.Key, pair => Driver(pair.Value, component.Id, pair.Key))
        };
        var defaults = schema?.Inputs.Where(input => input.ComponentDefault.HasValue)
            .ToDictionary(port => port.Id, port => port.ComponentDefault!.Value) ?? [];
        foreach (var (key, value) in component.Parameters)
        {
            defaults[key] = value;
        }
        foreach (var (key, value) in defaults)
        {
            if (item.Music.ContainsKey(key) || item.Curves.Any(curve => curve.Property == key))
            {
                continue;
            }
            var label = schema?.Inputs.FirstOrDefault(port => port.Id == key)?.Name ?? key;
            Value(item.Id, key, value, $"{script.Label} · {label}");
        }
        return item;
    }

    private PropertyDriver Driver(PropertyDriver driver, Guid owner, string property)
    {
        var controller = driver.ControllerId;
        if (controller is { } existing)
        {
            if (ids.TryGetValue(existing, out var mapped))
            {
                controller = mapped;
            }
            else if (document.Sequence.Controllers.FirstOrDefault(item => item.Id == existing) is { } music)
            {
                controller = External(LayerEffectPortKind.Music, owner, property, music.Name, existing);
            }
            else
            {
                throw Invalid($"{source.Name} / {property} / {existing:N}");
            }
        }
        var address = driver.Source;
        if (address is { } prior)
        {
            if (source.Effects.Any(item => item.Id == prior.ObjectId) && !ids.ContainsKey(prior.ObjectId))
            {
                throw Invalid($"{source.Name} / {prior.Property}");
            }
            address = prior with { ObjectId = Object(owner, property, prior.ObjectId) };
        }
        return driver with
        {
            Id = Guid.NewGuid(), ControllerId = controller, Source = address,
            Mapping = driver.Mapping is null ? null : driver.Mapping with { Curve = [.. driver.Mapping.Curve] },
            Bypass = [.. driver.Bypass]
        };
    }

    private Guid Object(Guid owner, string key, Guid id) => id == Guid.Empty ? id :
        ids.TryGetValue(id, out var mapped) ? mapped : External(LayerEffectPortKind.Object, owner, key, key, id);

    private static InvalidOperationException Invalid(string dependency) =>
        new(LanguageCatalog.Format("LayerEffectInvalid", dependency));
}
