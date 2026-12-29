using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Rendering;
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
                Update(JsonSerializer.Serialize(new TextStyleAsset(item.Id, style with { FontAssetId = id, FaceIndex = 0 }), resourceJson)));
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
            return new(new(item.Id, field, ["Shader"], asset.ShaderId, false), id =>
                Save(asset with { ShaderId = id!.Value }));
        }
        if (field.StartsWith("PassShader.", StringComparison.Ordinal) &&
            int.TryParse(field.AsSpan("PassShader.".Length), out var index) && (uint)index < asset.Passes.Length)
        {
            var pass = asset.Passes[index];
            var inherited = pass.ShaderId == Guid.Empty;
            return new(new(item.Id, field, ["Shader"], inherited ? asset.ShaderId : pass.ShaderId, true)
            {
                InheritedFrom = item.Id, IsOverride = !inherited
            }, id =>
            {
                var passes = asset.Passes.ToArray();
                passes[index] = pass with { ShaderId = id ?? Guid.Empty };
                return Save(asset with { Passes = passes });
            });
        }
        var property = TextureSlot(document, asset, field);
        Guid? current = asset.Textures.TryGetValue(property.Name, out var value) ? value : null;
        return new(new(item.Id, field, ["Image", "Video"], current, true), id =>
            Update(JsonSerializer.Serialize(WithTexture(asset, property.Name, id), resourceJson)));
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
        if (effect.Material is { } material)
        {
            if (field == nameof(MaterialInstance.MaterialId))
            {
                return new(new(effect.Id, field, ["Material"], material.MaterialId, false) { Locked = locked }, id =>
                {
                    var next = document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing && r.Extension == ".nvmat")
                        ?? throw ReferenceChanged();
                    using var program = LoadMaterial(document, ReadMaterial(next));
                    return Change(effect with { Material = material with { MaterialId = next.Id } });
                });
            }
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
        var graph = document.Graphs.Concat(TransitionPresets.All).FirstOrDefault(g => g.Id == effect.GraphId)
            ?? throw ReferenceChanged();
        if (field == nameof(EffectInstance.GraphId))
        {
            return new(new(effect.Id, field, ["Graph"], effect.GraphId, false) { Locked = locked }, id =>
            {
                var next = document.Graphs.SingleOrDefault(g => g.Id == id && g.Kind == graph.Kind) ?? throw ReferenceChanged();
                GraphReferences.Resolve(next.Graph, document.Graphs, next);
                if (graph.Definition?.Ports.Any(port => effect.OverridesInput(port.Id) &&
                        next.Definition?.Ports.Any(item => item.Id == port.Id && item.Kind == port.Kind) != true) == true ||
                    next.Definition?.Ports.Any(port => port.Kind != LayerEffectPortKind.Value &&
                        !effect.Bindings.ContainsKey(port.Id.ToString("N"))) == true ||
                    graph.Graph.Nodes.Any(previous => effect.OverridesInput(previous.Id) &&
                    !next.Graph.Nodes.Any(node => node.Id == previous.Id && node.Kind == previous.Kind &&
                        previous.Ports.Select(port => (port.Id, port.IsOutput, port.Type)).ToHashSet()
                            .SetEquals(node.Ports.Select(port => (port.Id, port.IsOutput, port.Type))))))
                {
                    throw new InvalidOperationException(UiLanguage.Get("InspectorPortsMismatch"));
                }
                return Change(effect with { GraphId = next.Id });
            });
        }
        var key = field.StartsWith("Bindings.", StringComparison.Ordinal) ? field["Bindings.".Length..] : field;
        if (graph.Definition?.Ports.SingleOrDefault(port => port.Id.ToString("N") == key) is { } declared &&
            LayerEffectField(graph, effect, declared, locked) is { } target)
        {
            return new(target, id => Change(effect.Bind(key, id)));
        }
        if (!Guid.TryParse(key, out var nodeId) || graph.Graph.Nodes.FirstOrDefault(node => node.Id == nodeId) is not { } input)
        {
            throw ReferenceChanged();
        }
        key = input.Id.ToString("N");
        var blackboard = GraphBlackboard.Inputs(graph.Graph).Contains(input);
        var kind = InputAssetKind(input);
        var overridden = effect.Bindings.TryGetValue(key, out var binding);
        return new(new(effect.Id, field, InputTypes(kind), overridden ? binding : input.AssetId, true)
        {
            Locked = locked, RequiresAudio = kind == AssetKind.Audio, InheritedFrom = graph.Id, IsOverride = overridden,
            TimelineSourceKind = kind
        }, id => blackboard ? EffectInputs.Bind(document, effect.Id, input.Id, id, TransitionPresets.All) :
            Change(effect.Bind(key, id)));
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
            "Layer" => AssetKind.Image,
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
                var child = document.Graphs.FirstOrDefault(g => g.Id == id && g.Kind == GraphKind.Subgraph)
                    ?? throw ReferenceChanged();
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
                if (currentVersion is not { } version || !version.Matches(document.Scripts, document.Resources))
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
