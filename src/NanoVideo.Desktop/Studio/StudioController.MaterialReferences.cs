using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private static AssetReferenceBinding ResourceReference(ProjectDocument document, ProjectResource item, string field)
    {
        ProjectDocument Update(string source) => document with
        {
            Resources = document.Resources.Select(r => r.Id == item.Id ? r with { Source = source } : r).ToArray()
        };
        if (item.Extension == ".nvstyle" && field == nameof(TextStyle.FontAssetId))
        {
            var style = ReadStyle(item);
            return new(new(item.Id, field, ["Font"], style.FontAssetId, true), id =>
            {
                var next = TextStyles.WithFont(style, id);
                return next == style ? document : Update(JsonSerializer.Serialize(new TextStyleAsset(item.Id, next), resourceJson));
            });
        }
        if (item.Extension != ".nvmat")
        {
            throw ReferenceChanged();
        }
        var asset = ReadMaterial(item);
        ProjectDocument Save(MaterialAsset next)
        {
            using var program = LoadMaterial(document, next);
            return Update(JsonSerializer.Serialize(next, resourceJson));
        }
        if (field == nameof(MaterialAsset.ShaderId))
        {
            return new(new(item.Id, field, asset.Passes.Length == 0 ? ["Shader", "Graph"] : ["Shader"], asset.ShaderId, false), id =>
                Save(WithShader(asset, null, id)));
        }
        if (field.StartsWith("PassShader.", StringComparison.Ordinal) &&
            int.TryParse(field.AsSpan("PassShader.".Length), out var index) && (uint)index < asset.Passes.Length)
        {
            var pass = asset.Passes[index];
            var inherited = pass.ShaderId == Guid.Empty;
            return new(new(item.Id, field, ["Shader"], inherited ? asset.ShaderId : pass.ShaderId, true)
            {
                InheritedFrom = item.Id, IsOverride = !inherited
            }, id => Save(WithShader(asset, index, id)));
        }
        var property = TextureSlot(document, asset, field);
        Guid? current = asset.Textures.TryGetValue(property.Name, out var value) ? value : null;
        return new(new(item.Id, field, ["Image", "Video"], current, true), id =>
            Update(JsonSerializer.Serialize(WithTexture(asset, property.Name, id), resourceJson)));
    }

    private static MaterialAsset WithShader(MaterialAsset asset, int? pass, Guid? shader)
    {
        // Keep unmatched settings so the original shader can restore them by name and type.
        if (pass is not { } index)
        {
            return asset with { ShaderId = shader ?? throw ReferenceChanged() };
        }
        var passes = asset.Passes.ToArray();
        passes[index] = passes[index] with { ShaderId = shader ?? Guid.Empty };
        return asset with { Passes = passes };
    }

    private static ShaderProperty TextureSlot(ProjectDocument document, MaterialAsset asset, string field)
    {
        var name = field.StartsWith("Textures.", StringComparison.Ordinal) ? field["Textures.".Length..] : field;
        using var program = LoadMaterial(document, asset);
        return program.Properties.SingleOrDefault(p => p.Name == name && p.IsTextureSlot && p.Widget != "hide" &&
            program.UsesTexture(p.Name)) ?? throw ReferenceChanged();
    }

    private static MaterialAsset WithTexture(MaterialAsset source, string name, Guid? id)
    {
        var textures = new Dictionary<string, Guid>(source.Textures);
        if (id.HasValue)
        {
            textures[name] = id.Value;
        }
        else
        {
            textures.Remove(name);
        }
        return source with { Textures = textures };
    }

    private AssetReferenceBinding EffectReference(ProjectDocument document, Track track, EffectInstance effect, string field)
    {
        var locked = TimelineProperties.IsLocked(document.Sequence, track);
        ProjectDocument Change(EffectInstance next) => document with
        {
            Sequence = TimelineProperties.ChangeEffect(document.Sequence, effect.Id, _ => next)
        };
        if (field == nameof(MaterialInstance.MaterialId) &&
            (effect.Material is not null || effect.Role is EffectRole.ContentMaterial or EffectRole.MaterialEffect or EffectRole.VisualEffect))
        {
            var clear = effect.Role is EffectRole.ContentMaterial or EffectRole.MaterialEffect or EffectRole.VisualEffect;
            return new(new(effect.Id, field, ["Material"], effect.Material?.MaterialId, clear) { Locked = locked },
                id => Change(effect with { Material = SelectMaterial(document, effect.Material, id) }));
        }
        var graph = document.Graphs.Concat(GraphPresets.All).FirstOrDefault(g => g.Id == effect.GraphId);
        if (field == "Bindings.TextTiming")
        {
            return SupportsTextTiming(effect, graph) ? TimelineBinding("TextTiming") : throw ReferenceChanged();
        }
        if (field == "Bindings.Anchor")
        {
            return graph?.Kind is GraphKind.Generator or GraphKind.Filter && !UsesOnlyMaterial(effect)
                ? TimelineBinding("Anchor") : throw ReferenceChanged();
        }
        if (effect.Material is { } material &&
            (effect.Role != EffectRole.VisualEffect || field.StartsWith("Textures.", StringComparison.Ordinal)))
        {
            var item = document.Resources.FirstOrDefault(r => r.Id == material.MaterialId && !r.Missing && r.Extension == ".nvmat")
                ?? throw ReferenceChanged();
            var shared = ReadMaterial(item);
            var slot = TextureSlot(document, shared, field);
            var owned = material.Textures.TryGetValue(slot.Name, out var local);
            Guid? current = owned ? local : shared.Textures.TryGetValue(slot.Name, out var source) ? source : null;
            return new(new(effect.Id, field, ["Image", "Video"], current, true)
            {
                InheritedFrom = shared.Id, IsOverride = owned, Locked = locked
            }, id => Change(id.HasValue ? MaterialEdits.Override(effect, slot, WithTexture(shared, slot.Name, id)) :
                MaterialEdits.FollowShared(effect, slot.Name)));
        }
        if (field == nameof(EffectInstance.GraphId))
        {
            var graphKind = track.Clips.Any(clip => clip.Generator?.Id == effect.Id) ? GraphKind.Generator :
                track.Transitions.Any(transition => transition.Effect.Id == effect.Id) ? GraphKind.Transition :
                ComponentCatalog.Get(effect.Role).Graph ?? throw ReferenceChanged();
            var clear = graphKind != GraphKind.Generator && !track.Transitions.Any(t => t.Effect.Id == effect.Id);
            return new(new(effect.Id, field, ["Graph"], effect.GraphId == Guid.Empty ? null : effect.GraphId, clear) { Locked = locked }, id =>
            {
                if (!id.HasValue && clear)
                {
                    return Change(effect with { GraphId = Guid.Empty });
                }
                var next = document.Graphs.Concat(GraphPresets.All).SingleOrDefault(g => g.Id == id && g.Kind == graphKind && g.HasTimelineOutput)
                    ?? throw ReferenceChanged();
                GraphReferences.Resolve(next.Graph, document.Graphs, next);
                if (!ClipComponents.CanRebindGraph(effect, graph, next) ||
                    !ClipComponents.CanRebindOutputs(document.Sequence, effect, graph, next))
                {
                    throw new InvalidOperationException(UiLanguage.Get("InspectorPortsMismatch"));
                }
                return Change(effect with { GraphId = next.Id });
            });
        }
        if (graph is null)
        {
            throw ReferenceChanged();
        }
        var key = field.StartsWith("Bindings.", StringComparison.Ordinal) ? field["Bindings.".Length..] : field;
        if (graph.Definition?.Ports.SingleOrDefault(port => port.Id.ToString("N") == key) is { } declared &&
            LayerEffectField(graph, effect, declared, locked) is { } target)
        {
            return new(target, id =>
            {
                if (target.ObjectKind is { } objectKind && id.HasValue && !ComponentObjects.Accepts(objectKind, document, id.Value))
                {
                    throw new InvalidOperationException(UiLanguage.Format("ScriptObjectTypeMismatch", declared.Label));
                }
                return Change(effect.Bind(key, id));
            });
        }
        if (!Guid.TryParse(key, out var nodeId) || graph.Graph.Nodes.FirstOrDefault(node => node.Id == nodeId) is not { } input)
        {
            throw ReferenceChanged();
        }
        key = input.Id.ToString("N");
        if (input.Kind == "LayerProperties")
        {
            return TimelineBinding(key);
        }
        var blackboard = GraphBlackboard.Inputs(graph.Graph).Contains(input);
        var kind = InputAssetKind(input);
        var overridden = effect.Bindings.TryGetValue(key, out var binding);
        return new(new(effect.Id, field, InputTypes(kind), overridden ? binding : input.AssetId, true)
        {
            Locked = locked, RequiresAudio = kind == AssetKind.Audio, InheritedFrom = graph.Id, IsOverride = overridden,
            TimelineSourceKind = blackboard && input.Ports[0].Type == "Texture2D" ? null : kind,
            HasAdditionalBindings = effect.AdditionalBindings.ContainsKey(key)
        }, id => blackboard ? EffectInputs.Bind(document, effect.Id, input.Id, id, GraphPresets.All) :
            Change(effect.Bind(key, id)));

        AssetReferenceBinding TimelineBinding(string name)
        {
            var current = effect.Bindings.TryGetValue(name, out var value) ? (Guid?)value : null;
            return new(new(effect.Id, field, ["Track", "Clip"], current, true)
            {
                Locked = locked,
                HasAdditionalBindings = effect.AdditionalBindings.ContainsKey(name),
                ObjectKind = name == "TextTiming" ? ComponentObjectKind.TextTiming : ComponentObjectKind.ImageSource
            }, id => Change(effect.Bind(name, id)));
        }
    }

    private static AssetKind InputAssetKind(VisualNode node) => node.Kind switch
    {
        "Midi" => AssetKind.Midi,
        "Audio" => AssetKind.Audio,
        "Image" => AssetKind.Image,
        "GraphInput" when !node.Settings.ContainsKey("Role") => node.Ports.Single().Type switch
        {
            "Notes" => AssetKind.Midi,
            "Audio" => AssetKind.Audio,
            "Layer" or "Texture2D" => AssetKind.Image,
            _ => throw ReferenceChanged()
        },
        _ => throw ReferenceChanged()
    };

    private static string[] InputTypes(AssetKind kind) =>
        Enum.GetValues<AssetKind>().Where(candidate => SourceCompatibility.Accepts(kind, candidate))
            .Select(candidate => candidate.ToString()).ToArray();

    private AssetReferenceBinding NodeReference(ProjectDocument document, GraphAsset graph, VisualNode node, string field)
    {
        ProjectDocument Replace(VisualNode value)
        {
            var next = graph with { Graph = graph.Graph with
            {
                Nodes = graph.Graph.Nodes.Select(n => n.Id == node.Id ? value : n).ToArray()
            } };
            var updated = document with { Graphs = document.Graphs.Select(g => g.Id == graph.Id ? next : g).ToArray() };
            GraphReferences.Resolve(next.Graph, updated.Graphs, next);
            return updated;
        }
        if (field == nameof(VisualNode.AssetId))
        {
            var kind = InputAssetKind(node);
            return new(new(node.Id, field, InputTypes(kind), node.AssetId, true) { RequiresAudio = kind == AssetKind.Audio },
                id => Replace(node with { AssetId = id }));
        }
        if (field == nameof(VisualNode.MaterialId) && node.Kind == "LoadMaterial")
        {
            return new(new(node.Id, field, ["Material"], node.MaterialId, true), id =>
            {
                if (id.HasValue)
                {
                    var resource = document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing && r.Extension == ".nvmat")
                        ?? throw ReferenceChanged();
                    using var program = LoadMaterial(document, ReadMaterial(resource));
                }
                return Replace(node with { MaterialId = id });
            });
        }
        if (field == nameof(VisualNode.GraphId) && node.Kind == "Subgraph")
        {
            return new(new(node.Id, field, ["Graph"], node.GraphId, false), id =>
            {
                var child = document.Graphs.FirstOrDefault(g => g.Id == id) ?? throw ReferenceChanged();
                Subgraphs.ValidateReferences(new([Subgraphs.Instance(child, 0, 0)], []), document.Graphs, graph);
                var ports = Subgraphs.Ports(child);
                var connected = graph.Graph.Connections.Where(edge => edge.From == node.Id || edge.To == node.Id);
                foreach (var edge in connected)
                {
                    var outgoing = edge.From == node.Id;
                    var key = outgoing ? edge.Output : edge.Input;
                    if (!node.Ports.Any(previous => previous.Id == key && previous.IsOutput == outgoing &&
                        ports.Any(port => port.Id == key && port.IsOutput == outgoing && port.Type == previous.Type)))
                    {
                        throw new InvalidOperationException(UiLanguage.Get("SequenceInvalidInputSource"));
                    }
                }
                return Replace(node with { GraphId = id, Ports = ports });
            });
        }
        if (field == nameof(VisualNode.ScriptId) && node.Kind is "Shader" or "Code" or "Draw")
        {
            return new(new(node.Id, field, [node.Kind == "Shader" ? "Shader" : "Script"], node.ScriptId, false), id =>
            {
                if (currentVersion is not { } version || !version.Matches(document.Scripts, document.Resources, document.Graphs))
                {
                    throw ReferenceChanged();
                }
                var script = version.Scripts.SingleOrDefault(s => s.Id == id && s.IsNode && s.Kind == node.Kind)
                    ?? throw ReferenceChanged();
                if (node.Kind == "Shader")
                {
                    using var pass = new RuntimeEffectPass(ShaderIncludes.Expand(document.Resources, script.Path ?? "", script.Source));
                }
                else if (!version.Build.Success ||
                    version.Build.Analysis(script.Id) is not { Success: true, IsComponent: false, IsEditorTool: false })
                {
                    throw ReferenceChanged();
                }
                if (!node.Ports.Select(p => (p.Id, p.IsOutput, p.Type)).ToHashSet()
                    .SetEquals(script.Ports.Select(p => (p.Id, p.IsOutput, p.Type))))
                {
                    throw new InvalidOperationException(UiLanguage.Get("InspectorPortsMismatch"));
                }
                return Replace(node with { ScriptId = script.Id, Source = script.Source, Ports = script.Ports });
            });
        }
        throw ReferenceChanged();
    }
}
