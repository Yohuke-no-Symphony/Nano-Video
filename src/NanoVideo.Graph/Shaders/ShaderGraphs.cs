using System.Text.RegularExpressions;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static partial class ShaderGraphs
{
    public static IReadOnlyList<string> Kinds { get; } = NodeCatalog.Kinds.Keys.Where(IsSupported).ToArray();
    public static IReadOnlyList<string> PropertyTypes { get; } = ["Number", "Vector2", "Vector3", "Vector4", "Texture2D"];

    public static bool IsSupported(string kind) => kind is "Number" or "Math" or "CombineVector2" or "SplitVector2" or
        "GraphInput" or "BlackboardRead" or "Subgraph" || kind != "Shader" && kind.StartsWith("Shader", StringComparison.Ordinal)
        && NodeCatalog.IsBuiltIn(kind);

    public static GraphAsset Create(string name)
    {
        var position = CreateNode("ShaderPosition", 32, 32);
        var uv = CreateNode("ShaderUV", 32, 172);
        var vertex = CreateNode("ShaderVertex", 320, 32);
        var texture = CreateNode("ShaderTexture", 32, 342);
        var sample = CreateNode("ShaderSample", 320, 325);
        var pixel = CreateNode("ShaderPixel", 610, 325);
        return new(Guid.NewGuid(), name, new([position, uv, vertex, texture, sample, pixel],
        [
            new(position.Id, "value", vertex.Id, "position"),
            new(uv.Id, "value", vertex.Id, "uv"),
            new(texture.Id, "texture", sample.Id, "texture"),
            new(uv.Id, "value", sample.Id, "uv"),
            new(sample.Id, "value", pixel.Id, "color")
        ])) { Kind = GraphKind.Shader };
    }

    public static VisualNode CreateNode(string kind, double x, double y)
    {
        if (!Kinds.Contains(kind))
        {
            throw new ArgumentException(LanguageCatalog.Format("NodeUnknownKind", kind), nameof(kind));
        }
        return NodeCatalog.Create(kind, x, y);
    }

    public static VisualNode Property(string label, string type, double x, double y)
    {
        if (!PropertyTypes.Contains(type))
        {
            throw new ArgumentException(LanguageCatalog.Get("GraphInvalidInterface"), nameof(type));
        }
        if (type is "Number" or "Vector2")
        {
            return Subgraphs.Port(true, label, type, x, y);
        }
        return new(Guid.NewGuid(), "GraphInput", label, x, y) { Ports = [new("value", label, type, true)] };
    }

    public static string UniformName(VisualNode input) => input.Settings.TryGetValue("Name", out var name)
        && !string.IsNullOrWhiteSpace(name) ? name : $"nv_p_{input.Id:N}";

    public static string ResourceName(VisualNode node) => node.Settings.GetValueOrDefault("Resource", $"nv_state_{node.Id:N}");

    private static readonly HashSet<string> reserved =
    [
        "inputLayer", "inputLayerB", "outputLayer", "resolution", "time", "clipTime", "sourceTime", "energy",
        "motion", "bandCount", "anchor", "chapter", "chapterTime", "chapterProgress", "progress", "score", "spectrum",
        "tint", "elementCount", "input", "inputB", "layer", "series", "VSMain", "PSMain", "CSMain", "linearSampler"
    ];

    public static string ValidatePropertyName(VisualNode node)
    {
        var name = node.Kind switch
        {
            "GraphInput" => UniformName(node),
            "ShaderCompute" or "ShaderComputeBuffer" => ResourceName(node),
            _ => throw Error(node, "GraphInvalidInterface")
        };
        if (!Identifier(name) || reserved.Contains(name) || Core.Frames.TextTimingShader.FieldType(name) is not null ||
            name.StartsWith("previous_", StringComparison.Ordinal) ||
            node.Kind == "GraphInput" && name.StartsWith("nv_", StringComparison.Ordinal) && name != $"nv_p_{node.Id:N}")
        {
            throw Error(node, "ShaderGraphProperty", name);
        }
        return name;
    }

    public static VisualNode Function(VisualNode node, string source, string entry)
    {
        if (node.Kind != "ShaderFunction" || !Identifier(entry))
        {
            throw Error(node, "ShaderFunctionSignature", entry);
        }
        var text = Regex.Replace(source, @"/\*.*?\*/|//[^\r\n]*", " ", RegexOptions.Singleline);
        var definitions = Regex.Matches(text, @"\b(float[234]?)\s+" + entry + @"\s*\(([^()]*)\)\s*\{");
        if (definitions.Count != 1)
        {
            throw Error(node, "ShaderFunctionSignature", entry);
        }
        var signature = definitions[0];
        var ports = new List<NodePort>();
        var args = signature.Groups[2].Value.Trim();
        if (args.Length > 0)
        {
            foreach (var argument in args.Split(','))
            {
                var match = Regex.Match(argument, @"^\s*(?:in\s+)?(float[234]?|Texture2D(?:\s*<\s*float4\s*>)?)\s+([a-zA-Z_]\w*)\s*$");
                var id = match.Groups[2].Value;
                if (!match.Success || ports.Any(port => port.Id == id))
                {
                    throw Error(node, "ShaderFunctionSignature", entry);
                }
                ports.Add(new(id, id, PortType(match.Groups[1].Value), false));
            }
        }
        ports.Add(new("value", LanguageCatalog.DefaultText("PortResult"), PortType(signature.Groups[1].Value), true));
        return node with
        {
            Settings = new(node.Settings) { ["Function"] = entry },
            Source = node.ScriptId is null ? source : "",
            Ports = [.. ports]
        };
    }

    public static ShaderGraphProgram Compile(GraphAsset graph, Func<Guid, string>? source = null,
        IReadOnlyList<GraphAsset>? definitions = null)
    {
        var available = definitions ?? [];
        if (graph.Graph.Nodes.Any(n => n.Kind == "GraphOutput"))
        {
            ValidateSubgraph(graph, source, available);
            // Function-specific parameters such as StructuredBuffer must stay out of the root material's uniforms.
            var stages = graph.Graph.Nodes.Where(node => node.Kind is
                "ShaderVertex" or "ShaderPixel" or "ShaderCompute" or "ShaderComputeBuffer");
            graph = graph with { Graph = Upstream(graph.Graph, stages) };
        }
        if (graph.Graph.Nodes.Any(n => n.Kind == "Subgraph"))
        {
            Subgraphs.ValidateReferences(graph.Graph, available, graph);
            var children = GraphReferences.Resolve(graph.Graph, available, graph);
            foreach (var child in children.Where(child => child.Id != graph.Id))
            {
                ValidateInterface(child, source, available);
            }
            graph = graph with { Graph = new SubgraphExpansion(available, true).Expand(graph.Graph) };
        }
        return new ShaderGraphCompiler(graph, source).Compile();
    }

    internal static bool Identifier(string name) => Regex.IsMatch(name, @"\A[A-Za-z_][A-Za-z0-9_]*\z");

    internal static InvalidDataException Error(VisualNode node, string code, params object[] args)
    {
        var error = new InvalidDataException($"{NodeLabels.Title(node)} [{node.Id:N}] · {LanguageCatalog.Format(code, args)}");
        error.Data["NodeId"] = node.Id;
        return error;
    }

    private static string PortType(string type) => type switch
    {
        "float" => "Number",
        "float2" => "Vector2",
        "float3" => "Vector3",
        "float4" => "Vector4",
        _ => "Texture2D"
    };
}
