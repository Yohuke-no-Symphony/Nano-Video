using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Assets;

// Preview inputs are local to one Inspector. A render receives a snapshot, never a live editor document.
internal sealed class InspectorScene
{
    private readonly ProjectFile source;
    private readonly GraphAsset? graph;
    private readonly Dictionary<Guid, PropertyValue> parameters = [];
    private readonly Dictionary<string, Guid> bindings = [];
    private readonly bool logic;
    private readonly Guid?[] images = new Guid?[2];

    public InspectorScene(ProjectFile source, Guid id, GraphAsset? graph)
    {
        if (graph is null)
        {
            this.source = source with { Document = TimelineFiles.Activate(source.Document, id) };
            return;
        }
        this.source = source;
        this.graph = graph;
        var ports = Subgraphs.Ports(graph);
        Inputs = ports.Where(port => !port.IsOutput).ToArray();
        var outputs = ports.Where(port => port.IsOutput).ToArray();
        var referenced = new HashSet<Guid> { id };
        var parents = source.Document.Graphs.SelectMany(g => g.Graph.Nodes.Where(n => n.GraphId.HasValue)
            .Select(n => (Child: n.GraphId!.Value, Parent: g.Id))).ToLookup(pair => pair.Child, pair => pair.Parent);
        var queue = new Queue<Guid>(referenced);
        while (queue.TryDequeue(out var child))
        {
            foreach (var parent in parents[child].Where(referenced.Add))
            {
                queue.Enqueue(parent);
            }
        }
        Contexts = source.Document.Timelines.Where(t => ProjectReferences.Effects(t.Sequence)
            .Any(effect => referenced.Contains(effect.GraphId))).ToArray();
        logic = graph.Kind is GraphKind.Property or GraphKind.Script ||
            graph.Kind is GraphKind.Subgraph or GraphKind.ShaderSubgraph &&
            outputs.Length > 0 && ports.All(port => LogicGraphs.Types.Contains(port.Type)) &&
            graph.Graph.Nodes.All(node => LogicGraphs.IsSupported(GraphKind.Property, node.Kind));
        ImageCount = graph.Kind switch
        {
            GraphKind.Transition => 2,
            GraphKind.Filter or GraphKind.Shader or GraphKind.ShaderSubgraph when !logic => 1,
            GraphKind.Vfx or GraphKind.Generator => 0,
            _ => Math.Min(2, Inputs.Count(port => port.Type == "Layer"))
        };
        foreach (var node in graph.Graph.Nodes)
        {
            if (GraphInputDefaults.TryGet(node, out var value))
            {
                parameters.Add(node.Id, value);
            }
        }
    }

    internal int ImageCount { get; }
    internal NodePort[] Inputs { get; } = [];
    internal TimelineDocument[] Contexts { get; } = [];
    internal TimelineDocument? Context { get; set; }
    internal bool IsLogic => Context is null && logic;
    internal FrameRate Rate => Context?.FrameRate ?? source.Document.FrameRate;
    internal IEnumerable<(string Id, string Label, AssetKind Kind, Guid? Default)> AssetInputs()
    {
        if (graph is null)
        {
            yield break;
        }
        foreach (var node in graph.Graph.Nodes)
        {
            var kind = node.Kind switch
            {
                "Midi" => AssetKind.Midi,
                "Image" => AssetKind.Image,
                "Audio" => AssetKind.Audio,
                "GraphInput" when !node.Settings.ContainsKey("Role") => node.Ports[0].Type switch
                {
                    "Notes" => AssetKind.Midi,
                    "Audio" => AssetKind.Audio,
                    "Texture2D" => AssetKind.Image,
                    "Layer" when graph.Kind != GraphKind.Subgraph => AssetKind.Image,
                    _ => (AssetKind?)null
                },
                _ => null
            };
            if (kind.HasValue)
            {
                yield return (node.Id.ToString("N"), node.Label, kind.Value, node.AssetId);
            }
        }
    }

    internal IEnumerable<ProjectAsset> Assets => source.Document.Assets;
    internal IReadOnlyDictionary<Guid, PropertyValue> Parameters => parameters;
    internal void SetValue(Guid id, int axis, double value) => parameters[id] = parameters[id].WithComponent(axis, value);
    internal void SetImage(int slot, Guid? id) => images[slot] = id;

    internal void Bind(string key, Guid? id)
    {
        if (id is { } asset)
        {
            bindings[key] = asset;
        }
        else
        {
            bindings.Remove(key);
        }
    }

    internal const double SAMPLE_DURATION = 5;

    internal Func<long, CancellationToken, string> CompileValues()
    {
        var asset = graph!;
        var program = LogicGraphs.Compile(asset.Kind is GraphKind.Property or GraphKind.Script
            ? asset : asset with { Kind = GraphKind.Property }, source.Document.Graphs);
        var values = new Dictionary<Guid, PropertyValue>(parameters);
        var markers = source.Document.Sequence.Markers.Select(marker => (double)marker.Start).Order().ToArray();
        return (index, token) =>
        {
            var local = VideoTime.FromFrames(index, Rate);
            var frame = new FrameContext(index, Rate)
            {
                ClipSeconds = local, ClipSourceSeconds = local,
                TimelineProgress = local / SAMPLE_DURATION, SourceProgress = local / SAMPLE_DURATION
            };
            return string.Join(Environment.NewLine, program.Outputs.Select(port =>
            {
                var value = program.Evaluate(port.Id, frame, SAMPLE_DURATION, node => values[node.Id],
                    node => node.Kind == "OnMarker" ? markers : null, token);
                return $"{port.Name}    {value}";
            }));
        };
    }

    internal ProjectFile Snapshot()
    {
        if (Context is { } timeline)
        {
            return source with { Document = TimelineFiles.Activate(source.Document, timeline.Id) };
        }
        if (graph is null)
        {
            return source;
        }
        var unresolved = AssetInputs().Where(input => input.Default is null && !bindings.ContainsKey(input.Id) &&
                input.Kind is AssetKind.Midi or AssetKind.Audio)
            .Select(input => input.Label)
            .Concat(Inputs.Where(port => port.Type is "Series" or "StructuredBuffer").Select(port => $"{port.Name} ({port.Type})"))
            .ToArray();
        if (unresolved.Length > 0)
        {
            throw new InvalidDataException(UiLanguage.Format("InspectorPreview.Context",
                string.Join(", ", unresolved)));
        }

        var asset = graph;
        if (asset.Kind == GraphKind.Subgraph)
        {
            var slot = 0;
            var nodes = asset.Graph.Nodes.Select(node => node.Kind == "GraphInput" && node.Ports is [{ Type: "Layer" }]
                ? node with { Settings = new(node.Settings) { ["Role"] = slot++ == 0 ? "A" : "B" } } : node).ToArray();
            asset = asset with
            {
                Kind = slot switch { 0 => GraphKind.Generator, 1 => GraphKind.Filter, _ => GraphKind.Transition },
                Graph = asset.Graph with { Nodes = nodes }
            };
        }
        if (asset.Kind == GraphKind.ShaderSubgraph)
        {
            asset = ShaderSample(asset);
        }
        var effect = new EffectInstance(Guid.NewGuid(), asset.Id)
        {
            Role = asset.Kind switch
            {
                GraphKind.Vfx => EffectRole.VisualEffect,
                GraphKind.Shader => EffectRole.ShaderGraph,
                _ => EffectRole.Graph
            },
            Parameters = parameters.Where(pair => pair.Value.Count == 1)
                .ToDictionary(pair => pair.Key.ToString("N"), pair => pair.Value.X),
            VectorParameters = parameters.Where(pair => pair.Value.Count == 2)
                .ToDictionary(pair => pair.Key.ToString("N"), pair => pair.Value.Vector),
            ExtendedParameters = parameters.Where(pair => pair.Value.Count > 2)
                .ToDictionary(pair => pair.Key.ToString("N"), pair => pair.Value),
            Bindings = new(bindings)
        };
        var track = new Track(Guid.NewGuid(), asset.Name, TrackKind.Standard);
        var sample = new Clip(Guid.NewGuid(), asset.Name, ClipKind.Empty, 0, SAMPLE_DURATION);
        if (asset.Kind == GraphKind.Transition)
        {
            var a = Picture(0) with { Duration = 3 };
            var b = Picture(1) with { Start = 2, Duration = 3 };
            track = track with { Clips = [a, b], Transitions = [new(Guid.NewGuid(), a.Id, b.Id, 1, effect)] };
        }
        else
        {
            var clip = asset.Kind switch
            {
                GraphKind.Generator => sample with { Kind = ClipKind.Effect, Generator = effect },
                GraphKind.Vfx => sample with { Effects = [effect] },
                _ => Picture(0) with { Effects = [effect] }
            };
            track = track with { Clips = [clip] };
        }
        var original = source.Document;
        var document = new ProjectDocument(asset.Name, original.Width, original.Height, Rate)
        {
            Sequence = new() { Tracks = [track] },
            Graphs = [.. original.Graphs.Where(g => g.Id != asset.Id), asset],
            Assets = original.Assets, Resources = original.Resources, Scripts = original.Scripts,
            Folders = original.Folders, ScriptNamespace = original.ScriptNamespace,
            AssetFolderIds = original.AssetFolderIds, ScriptFolderIds = original.ScriptFolderIds
        };
        return source with { Document = document };
    }

    private Clip Picture(int index)
    {
        var clip = new Clip(Guid.NewGuid(), index == 0 ? "A" : "B", ClipKind.Shape, 0, SAMPLE_DURATION);
        return images[index] is { } id
            ? clip with { Kind = ClipKind.Image, AssetId = id }
            : clip with
            {
                Shape = new()
                {
                    Fill = index == 0 ? 0xFF204FA8 : 0xFFCC364D,
                    GradientEnd = index == 0 ? 0xFF52ECD4 : 0xFFFFCB67,
                    Radial = index == 1
                }
            };
    }

    private static GraphAsset ShaderSample(GraphAsset subgraph)
    {
        var wrapper = ShaderGraphs.Create(subgraph.Name);
        var instance = Subgraphs.Instance(subgraph, 0, 0);
        var pixel = wrapper.Graph.Nodes.Single(n => n.Kind == "ShaderPixel");
        var sample = wrapper.Graph.Nodes.Single(n => n.Kind == "ShaderSample");
        var texture = wrapper.Graph.Nodes.Single(n => n.Kind == "ShaderTexture");
        var color = instance.Ports.FirstOrDefault(port => port.IsOutput && port.Type == "Vector4")
            ?? throw new InvalidDataException(UiLanguage.Format("InspectorPreview.Context", "Vector4"));
        var edges = wrapper.Graph.Connections.Where(edge => edge.To != pixel.Id).ToList();
        foreach (var port in instance.Ports.Where(port => !port.IsOutput))
        {
            if (port.Type == "Vector4")
            {
                edges.Add(new(sample.Id, "value", instance.Id, port.Id));
            }
            else if (port.Type == "Texture2D")
            {
                edges.Add(new(texture.Id, "texture", instance.Id, port.Id));
            }
        }
        edges.Add(new(instance.Id, color.Id, pixel.Id, "color"));
        return wrapper with { Graph = new([.. wrapper.Graph.Nodes, instance], [.. edges]) };
    }
}
