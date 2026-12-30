using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Scripting;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Diagnostics;

internal sealed class ProjectDiagnostics(ProjectFile file)
{
    private readonly ProjectDocument document = file.Document;
    private readonly List<ConsoleEntry> entries = [];
    private readonly HashSet<Guid> missing = [];
    private readonly Dictionary<(Guid Id, int Face), bool> fontFaces = [];
    private HashSet<string>? families;
    private readonly Dictionary<(string Family, int Weight, int Width), string?> fontVariants = [];
    private readonly Dictionary<Guid, VisualNode[]> programs = [];
    private readonly Dictionary<Guid, string> graphErrors = [];

    internal ConsoleEntry[] Inspect(IEnumerable<ScriptDiagnostic> diagnostics, CancellationToken token = default)
    {
        foreach (var item in diagnostics)
        {
            entries.Add(new(item.IsError ? "Error" : "Warning", item.Id == "HLSL" ? "Shader" : "Script",
                $"{item.Id}  {item.Message}", item.FilePath, item.ScriptId, Line: item.Line, Column: item.Column));
        }
        foreach (var asset in document.Assets)
        {
            token.ThrowIfCancellationRequested();
            if (!File.Exists(AssetCatalog.Resolve(file, asset)))
            {
                missing.Add(asset.Id);
                entries.Add(new("Error", "Asset", UiLanguage.Format("ProjectReferenceFileMissing", asset.Name), asset.Path, asset.Id));
            }
        }
        foreach (var resource in document.Resources)
        {
            token.ThrowIfCancellationRequested();
            InspectResource(resource);
        }
        var roots = ProjectReferences.Sequences(document).SelectMany(ProjectReferences.Effects)
            .Select(effect => effect.GraphId).ToHashSet();
        foreach (var graph in document.Graphs)
        {
            token.ThrowIfCancellationRequested();
            InspectGraph(graph, roots.Contains(graph.Id));
        }
        foreach (var timeline in document.Timelines)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var sequence = timeline.Id == document.TimelineId ? document.Sequence : timeline.Sequence;
                InspectTimeline(timeline, sequence, token);
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or InvalidOperationException)
            {
                entries.Add(new("Error", "Timeline", error.Message, timeline.Name, TimelineId: timeline.Id));
            }
        }
        return [.. entries.Distinct()];
    }

    private void InspectResource(ProjectResource resource)
    {
        if (resource.Missing)
        {
            missing.Add(resource.Id);
            var level = resource.IsFont ? "Warning" : "Error";
            entries.Add(new(level, "Asset", UiLanguage.Format("ProjectReferenceFileMissing", resource.Name), resource.Path, resource.Id));
            return;
        }
        if (resource.Extension is not (".nvmat" or ".nvstyle"))
        {
            return;
        }
        try
        {
            if (resource.Extension == ".nvmat")
            {
                var material = JsonSerializer.Deserialize<MaterialAsset>(resource.Source);
                if (material is null || material.ShaderId == Guid.Empty && material.Passes.Length == 0)
                {
                    entries.Add(new("Error", "Asset", UiLanguage.Get("Console.ShaderRequired"), resource.Path, resource.Id));
                }
            }
            else
            {
                if (JsonSerializer.Deserialize<TextStyleAsset>(resource.Source)?.Style is { } style)
                {
                    InspectFont(new("Warning", "Asset", "", resource.Path, resource.Id), style);
                }
                else
                {
                    entries.Add(new("Error", "Asset", UiLanguage.Get("Console.Invalid"), resource.Path, resource.Id));
                }
                return;
            }
            foreach (var id in ResourceReferences.Dependencies(document, resource.Id).Distinct())
            {
                if (!document.Assets.Any(a => a.Id == id && !missing.Contains(id)) &&
                    !document.Resources.Any(r => r.Id == id && !r.Missing) && !document.Scripts.Any(s => s.Id == id && !s.Missing) &&
                    !document.Graphs.Any(g => g.Id == id && g.Kind == GraphKind.Shader))
                {
                    entries.Add(new("Error", "Asset", UiLanguage.Format("Console.Reference", id), resource.Path, resource.Id));
                }
            }
        }
        catch (JsonException error)
        {
            entries.Add(new("Error", "Asset", error.Message, resource.Path, resource.Id,
                Line: (int)(error.LineNumber ?? 0) + 1, Column: (int)(error.BytePositionInLine ?? 0) + 1));
        }
    }

    private void InspectFont(ConsoleEntry target, TextStyle style)
    {
        if (style.FontAssetId is { } id)
        {
            var resource = document.Resources.FirstOrDefault(r => r.Id == id);
            if (!fontFaces.TryGetValue((id, style.FaceIndex), out var valid))
            {
                if (resource is { Missing: false, IsFont: true } && style.FaceIndex >= 0)
                {
                    try
                    {
                        var path = AssetDisk.Resolve(file.DirectoryPath, resource.Path);
                        if (File.Exists(path))
                        {
                            using var face = SKTypeface.FromFile(path, style.FaceIndex);
                            valid = face is not null;
                        }
                    }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        valid = false;
                    }
                }
                fontFaces[(id, style.FaceIndex)] = valid;
            }
            if (valid)
            {
                return;
            }
            entries.Add(target with
            {
                Level = "Warning", Message = UiLanguage.Format("Console.ProjectFont", resource?.Path ?? id.ToString(), style.FaceIndex),
                AssetId = target.AssetId ?? resource?.Id
            });
        }
        if (!string.IsNullOrWhiteSpace(style.Family))
        {
            families ??= SKFontManager.Default.FontFamilies.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!families.Contains(style.Family))
            {
                entries.Add(target with { Level = "Warning", Message = UiLanguage.Format("Console.SystemFont", style.Family) });
                return;
            }
            if (style.Weight != 400 || style.Width != 5)
            {
                var key = (style.Family, style.Weight, style.Width);
                if (!fontVariants.TryGetValue(key, out var replacement))
                {
                    using var requested = new SKFontStyle(Math.Clamp(style.Weight, 1, 1000),
                        Math.Clamp(style.Width, 1, 9), style.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
                    using var face = SKFontManager.Default.MatchFamily(style.Family, requested);
                    replacement = face is not null && (face.FontWeight != style.Weight || face.FontWidth != style.Width)
                        ? $"{face.FamilyName} ({face.FontWeight}, {face.FontWidth})" : null;
                    fontVariants[key] = replacement;
                }
                if (replacement is not null)
                {
                    entries.Add(target with
                    {
                        Level = "Warning", Message = UiLanguage.Format("Console.Variant", style.Family, style.Weight, style.Width, replacement)
                    });
                }
            }
        }
    }

    private void InspectGraph(GraphAsset graph, bool mounted)
    {
        try
        {
            var inspection = GraphCompiler.Inspect(Subgraphs.Refresh(graph.Graph, document.Graphs));
            var invalid = inspection.InvalidNodes.Concat(inspection.InvalidConnections.Select(edge => edge.To)).Distinct().ToArray();
            foreach (var error in inspection.Errors)
            {
                var node = invalid.Length == 1 ? invalid[0] : (Guid?)null;
                entries.Add(new("Error", "Graph", error, graph.Path, GraphId: graph.Id, NodeId: node));
            }
            foreach (var node in graph.Graph.Nodes)
            {
                if (node.Kind == "LoadMaterial" && node.MaterialId is null)
                {
                    entries.Add(new("Warning", "Graph", UiLanguage.Get("GraphMaterialRequired"), graph.Path,
                        GraphId: graph.Id, NodeId: node.Id));
                }
                if (node.Kind is "SetMaterialFloat" or "SetMaterialVector" &&
                    string.IsNullOrWhiteSpace(node.Settings.GetValueOrDefault("Property")))
                {
                    entries.Add(new("Warning", "Graph", UiLanguage.Get("GraphMaterialPropertyRequired"), graph.Path,
                        GraphId: graph.Id, NodeId: node.Id));
                }
                if (node.Kind is "ApplyMaterial" or "SetMaterialFloat" or "SetMaterialVector" &&
                    !graph.Graph.Connections.Any(c => c.To == node.Id && c.Input == "material"))
                {
                    entries.Add(new("Warning", "Graph", UiLanguage.Format("GraphMaterialConnection", NodeLabels.Title(node)),
                        graph.Path, GraphId: graph.Id, NodeId: node.Id));
                }
                if (node.MaterialId is { } material && !document.Resources.Any(r => r.Id == material && !r.Missing && r.Extension == ".nvmat"))
                {
                    entries.Add(new("Error", "Graph", UiLanguage.Format("Console.Reference", material), graph.Path,
                        GraphId: graph.Id, NodeId: node.Id));
                }
                if (node.GraphId is { } child && !document.Graphs.Any(g => g.Id == child))
                {
                    entries.Add(new("Error", "Graph", UiLanguage.Format("PipelineMissingEffect", child), graph.Path,
                        GraphId: graph.Id, NodeId: node.Id));
                }
            }
            Subgraphs.ValidateReferences(graph.Graph, document.Graphs, graph);
            if (!mounted && Subgraphs.IsReferenceOnly(graph))
            {
                if (GraphModes.IsShader(graph.Kind))
                {
                    _ = InspectShader(graph, function: true);
                }
                return;
            }
            if (graph.Kind != GraphKind.Subgraph)
            {
                programs[graph.Id] = graph.Kind switch
                {
                    GraphKind.Shader or GraphKind.ShaderSubgraph => InspectShader(graph),
                    GraphKind.Vfx => VfxGraphs.Compile(graph, document.Graphs).Nodes,
                    GraphKind.Property or GraphKind.Script => [.. LogicGraphs.Compile(graph, document.Graphs).Nodes],
                    _ => EffectGraphs.Compile<object>(graph, document.Graphs).Nodes
                };
            }
        }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException or ArgumentException)
        {
            graphErrors[graph.Id] = error.Message;
            entries.Add(new("Error", "Graph", error.Message, graph.Path, GraphId: graph.Id));
        }
    }

    private VisualNode[] InspectShader(GraphAsset graph, bool function = false)
    {
        string Source(Guid id)
        {
            var script = document.Scripts.FirstOrDefault(s => s.Id == id && s.Kind == "Shader" && !s.Missing)
                ?? throw new InvalidDataException(UiLanguage.Get("MissingSource"));
            return ShaderIncludes.Expand(document.Resources, script.Path ?? "", script.Source);
        }
        if (function || graph.Kind == GraphKind.ShaderSubgraph)
        {
            ShaderGraphs.ValidateSubgraph(graph, Source, document.Graphs);
        }
        else
        {
            ShaderGraphs.Compile(graph, Source, document.Graphs);
        }
        return graph.Graph.Nodes;
    }

    private void InspectTimeline(TimelineDocument timeline, TimelineSequence sequence, CancellationToken token)
    {
        _ = new TimelineEngine(sequence);
        var clips = sequence.Tracks.SelectMany(t => t.Clips).ToDictionary(c => c.Id);
        var tracks = sequence.Tracks.Where(t => t.Kind == TrackKind.Standard).Select(t => t.Id).ToHashSet();
        var assets = document.Assets.Where(a => !missing.Contains(a.Id)).ToDictionary(a => a.Id);
        var local = clips.Keys.Concat(tracks).Concat(sequence.Markers.Select(m => m.Id)).Concat(assets.Keys)
            .Concat(sequence.Controllers.Select(c => c.Id)).ToHashSet();
        var root = new ConsoleEntry("Error", "Timeline", "", timeline.Name, TimelineId: timeline.Id);
        foreach (var track in sequence.Tracks)
        {
            token.ThrowIfCancellationRequested();
            var row = root with { TrackId = track.Id, Path = $"{timeline.Name} / {track.Name}" };
            InspectComponents(row, track.Id, track.Components);
            foreach (var effect in track.Effects)
            {
                InspectInstance(row, effect);
            }
            foreach (var transition in track.Transitions)
            {
                InspectInstance(row with { TransitionId = transition.Id, ClipId = transition.RightId }, transition.Effect);
            }
            foreach (var clip in track.Clips)
            {
                var position = row with { ClipId = clip.Id, Path = $"{row.Path} / {clip.Name}" };
                InspectComponents(position, clip.Id, clip.Components);
                if (clip.AssetId is { } asset && !assets.ContainsKey(asset))
                {
                    entries.Add(position with
                    {
                        Message = UiLanguage.Format("AssetClipRemoved", clip.Name),
                        AssetId = missing.Contains(asset) ? asset : null
                    });
                }
                if (clip.CompositionId is { } child && !document.Timelines.Any(t => t.Id == child))
                {
                    entries.Add(position with { Message = UiLanguage.Format("CompositionNotFound", clip.Name) });
                }
                if (clip.Text is { } text)
                {
                    if (text.StyleId is { } styleId)
                    {
                        CheckResource(position, styleId);
                    }
                    var resolved = TextStyles.Resolve(text, document.Resources);
                    var location = position with { AssetId = text.StyleId };
                    foreach (var offset in resolved.Runs.SelectMany(run => new[] { run.Start, run.End }).Prepend(0).Distinct())
                    {
                        if (offset >= 0 && offset < Math.Max(1, text.Content.Length))
                        {
                            InspectFont(location, TextStyles.At(resolved, offset));
                        }
                    }
                }
                if (clip.Generator is { } generator)
                {
                    InspectInstance(position, generator);
                }
                foreach (var effect in clip.Effects)
                {
                    InspectInstance(position, effect);
                }
            }
        }

        void InspectComponents(ConsoleEntry position, Guid owner, ScriptComponent[] components)
        {
            foreach (var component in components)
            {
                var target = position with
                {
                    Origin = "Script", AssetId = component.ScriptId, ComponentId = component.Id, ObjectId = owner,
                    Level = component.Enabled ? "Error" : "Warning"
                };
                if (!document.Scripts.Any(s => s.Id == component.ScriptId && !s.Missing))
                {
                    entries.Add(target with { Message = UiLanguage.Get("ScriptComponentMissing") });
                }
                foreach (var id in component.Objects.Values.Where(id => id != Guid.Empty))
                {
                    if (!local.Contains(id) && !sequence.Tracks.Any(t => t.Id == id) &&
                        !document.Resources.Any(r => r.Id == id && !r.Missing))
                    {
                        entries.Add(target with { Message = UiLanguage.Format("Console.Reference", id) });
                    }
                }
                foreach (var driver in component.Music.Values)
                {
                    if (driver.ControllerId is { } id && sequence.Controllers.All(c => c.Id != id))
                    {
                        entries.Add(target with { Message = UiLanguage.Format("Console.Reference", id) });
                    }
                }
            }
        }

        void CheckResource(ConsoleEntry position, Guid id)
        {
            if (!document.Resources.Any(r => r.Id == id && !r.Missing))
            {
                entries.Add(position with { Message = UiLanguage.Format("Console.Reference", id) });
            }
        }

        void InspectInstance(ConsoleEntry position, EffectInstance effect)
        {
            var target = position with { EffectId = effect.Id, Level = effect.Enabled ? "Error" : "Warning" };
            if (effect.Material is { } material)
            {
                CheckResource(target, material.MaterialId);
                foreach (var texture in material.Textures.Values.Where(id => !assets.ContainsKey(id)))
                {
                    entries.Add(target with { Message = UiLanguage.Format("Console.Reference", texture) });
                }
            }
            if (effect.MissingDependency)
            {
                entries.Add(target with { Level = "Warning", Message = UiLanguage.Get("ComponentNeedContent") });
            }
            if (!effect.UsesGraph)
            {
                return;
            }
            if (graphErrors.TryGetValue(effect.GraphId, out var failure))
            {
                entries.Add(target with { GraphId = effect.GraphId, Message = failure });
                return;
            }
            if (!programs.TryGetValue(effect.GraphId, out var nodes))
            {
                if (!GraphPresets.All.Any(p => p.Id == effect.GraphId))
                {
                    entries.Add(target with { Message = UiLanguage.Format("PipelineMissingEffect", effect.GraphId) });
                }
                return;
            }
            var bindings = new HashSet<Guid>();
            foreach (var node in nodes)
            {
                if (SourceResolver.InputKind(node) is not { } kind)
                {
                    continue;
                }
                bindings.Add(node.Id);
                var source = SourceResolver.Resolve(effect, node);
                var entry = target with { GraphId = effect.GraphId, NodeId = node.Id };
                if (source.Length == 0 && !(kind == AssetKind.Image && node.Kind is "EffectInput" or "GraphInput"))
                {
                    entries.Add(entry with { Level = "Warning", Message = UiLanguage.Format("AssetBindingMissing", NodeLabels.Title(node)) });
                }
                foreach (var id in source)
                {
                    if (!local.Contains(id))
                    {
                        entries.Add(entry with { Message = UiLanguage.Format("AssetBindingRemoved", NodeLabels.Title(node)) });
                    }
                    else if (!tracks.Contains(id) &&
                        !(clips.TryGetValue(id, out var clip) && SourceCompatibility.Accepts(kind, clip)) &&
                        !(assets.TryGetValue(id, out var media) && SourceCompatibility.Accepts(kind, media.Kind)))
                    {
                        entries.Add(entry with { Message = NodeLabels.Title(node) + " · " + UiLanguage.Get("SequenceInvalidInputSource") });
                    }
                }
            }
            foreach (var key in effect.Bindings.Keys)
            {
                var node = Guid.TryParse(key, out var id) ? id : (Guid?)null;
                if (node is { } sourceId && (bindings.Contains(sourceId) || nodes.All(n => n.Id != sourceId)))
                {
                    continue;
                }
                if (effect.Sources(key).Any(id => !local.Contains(id)))
                {
                    entries.Add(target with
                    {
                        GraphId = effect.GraphId, NodeId = node, Message = UiLanguage.Format("AssetSourceRemoved", key)
                    });
                }
            }
        }
    }

    internal static (Guid[] Path, Guid Node)? FindNode(GraphAsset graph, GraphAsset[] graphs, Guid expanded)
    {
        var pending = new Queue<(GraphAsset Graph, Guid[] Path, Guid? Owner)>();
        pending.Enqueue((graph, [], null));
        while (pending.TryDequeue(out var current))
        {
            foreach (var node in current.Graph.Graph.Nodes)
            {
                var id = current.Owner is { } owner ? GraphReferences.InstanceId(owner, node.Id) : node.Id;
                if (id == expanded)
                {
                    return (current.Path, node.Id);
                }
                if (node.Kind == "Subgraph" && !current.Path.Contains(node.Id) &&
                    graphs.FirstOrDefault(g => g.Id == node.GraphId) is { } child)
                {
                    pending.Enqueue((child, [.. current.Path, node.Id], id));
                }
            }
        }
        return null;
    }
}
