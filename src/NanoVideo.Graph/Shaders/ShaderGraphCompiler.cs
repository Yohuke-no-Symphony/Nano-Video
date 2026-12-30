using System.Globalization;
using System.Text;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

internal sealed partial class ShaderGraphCompiler
{
    private readonly GraphAsset asset;
    private readonly Func<Guid, string>? source;
    private readonly VisualNode[] ordered;
    private readonly Dictionary<Guid, VisualNode> nodes;
    private readonly Dictionary<(Guid Node, string Port), Connection> inputs;
    private readonly ILookup<Guid, Connection> incoming;
    private readonly Dictionary<string, Guid> uniforms = [];
    private readonly Dictionary<Guid, string> sources = [];
    private readonly Dictionary<Guid, string> functions = [];
    private readonly Dictionary<string, Guid> resources = [];
    private readonly Dictionary<string, string> declarations = [];
    private readonly Dictionary<(Guid, string), string> expressions = [];

    public ShaderGraphCompiler(GraphAsset asset, Func<Guid, string>? source)
    {
        this.asset = asset;
        this.source = source;
        if (asset.Kind != GraphKind.Shader)
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        var inspected = GraphCompiler.Inspect(asset.Graph);
        if (inspected.Errors.Count > 0)
        {
            var error = new InvalidDataException(string.Join(Environment.NewLine, inspected.Errors));
            error.Data["NodeId"] = inspected.InvalidConnections.Select(c => c.To).Concat(inspected.InvalidNodes).FirstOrDefault();
            throw error;
        }
        ordered = inspected.OrderedNodes;
        nodes = ordered.ToDictionary(node => node.Id);
        inputs = asset.Graph.Connections.ToDictionary(c => (c.To, c.Input));
        incoming = asset.Graph.Connections.ToLookup(c => c.To);
    }

    public ShaderGraphProgram Compile()
    {
        var pixels = ordered.Where(n => n.Kind == "ShaderPixel").ToArray();
        var vertices = ordered.Where(n => n.Kind == "ShaderVertex").ToArray();
        if (pixels.Length != 1 || vertices.Length > 1)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ShaderGraphOutput"));
        }
        foreach (var node in ordered)
        {
            if (node.Kind == "VectorRelay" &&
                node.Ports is [{ Type: "Vector2", IsOutput: false }, { Type: "Vector2", IsOutput: true }])
            {
                continue;
            }
            if (!ShaderGraphs.IsSupported(node.Kind))
            {
                throw ShaderGraphs.Error(node, "NodeUnknownKind", node.Kind);
            }
            if (node.Kind == "GraphInput")
            {
                var name = ShaderGraphs.UniformName(node);
                if (!ShaderGraphs.Identifier(name) || name.StartsWith("previous_", StringComparison.Ordinal) ||
                    name.StartsWith("nv_", StringComparison.Ordinal) && name != $"nv_p_{node.Id:N}" ||
                    reserved.Contains(name) || !uniforms.TryAdd(name, node.Id))
                {
                    throw ShaderGraphs.Error(node, "ShaderGraphProperty", name);
                }
                if (node.Ports is not [{ IsOutput: true, Id: "value" } port] || !ShaderGraphs.PropertyTypes.Contains(port.Type))
                {
                    throw ShaderGraphs.Error(node, "GraphInvalidInterface");
                }
            }
            else if (node.Kind is not ("BlackboardRead" or "ShaderFunction") &&
                !SamePorts(node, NodeCatalog.Create(node.Kind, node.X, node.Y)))
            {
                throw ShaderGraphs.Error(node, "GraphInvalidInterface");
            }
        }

        var pixel = pixels[0];
        var vertex = vertices.SingleOrDefault();
        var active = Dependencies([.. vertices, pixel], false);
        var transient = !ordered.Any(node => active.Contains(node.Id) &&
            node.Kind is "ShaderHistory" or "ShaderBufferHistory");
        var passes = new List<MaterialPass>();
        foreach (var node in ordered.Where(n => active.Contains(n.Id) && IsCompute(n)))
        {
            var name = ResourceName(node);
            if (uniforms.ContainsKey(name) || !resources.TryAdd(name, node.Id))
            {
                throw ShaderGraphs.Error(node, "ShaderGraphProperty", name);
            }
            BeginPass();
            var buffer = node.Kind == "ShaderComputeBuffer";
            var stage = Generate(node);
            var type = buffer ? "RWStructuredBuffer<float4>" : "RWTexture2D<float4>";
            Declare(name, type);
            sources.Add(node.Id, Header() + stage);
            passes.Add(new(node.Id)
            {
                ComputeEntry = "CSMain",
                ElementCount = buffer ? Dimension(node, "count") : 0,
                TransientStorage = transient
            });
        }
        BeginPass();
        var vs = vertex is null ? "" : Generate(vertex);
        var ps = Generate(pixel);
        sources.Add(pixel.Id, Header() + vs + ps);
        passes.Add(new(pixel.Id)
        {
            VertexEntry = vertex is null ? null : "VSMain",
            MeshColumns = vertex is null ? 0 : Dimension(vertex, "columns"),
            MeshRows = vertex is null ? 0 : Dimension(vertex, "rows")
        });
        var material = new MaterialAsset(asset.Id, pixel.Id)
        {
            Passes = [.. passes],
            Textures = GraphBlackboard.Inputs(asset.Graph)
                .Where(node => node.Ports is [{ Type: "Texture2D" }] && node.AssetId.HasValue)
                .ToDictionary(ShaderGraphs.UniformName, node => node.AssetId!.Value)
        };
        return new(material, sources.AsReadOnly(), uniforms.AsReadOnly());
    }

    private static readonly HashSet<string> reserved =
    [
        "inputLayer", "inputLayerB", "outputLayer", "resolution", "time", "clipTime", "sourceTime", "energy",
        "motion", "bandCount", "anchor", "chapter", "chapterTime", "chapterProgress", "progress", "score", "spectrum",
        "tint", "elementCount", "input", "inputB", "layer", "series", "VSMain", "PSMain", "CSMain", "linearSampler"
    ];

    private void BeginPass()
    {
        functions.Clear();
        declarations.Clear();
    }

    private static bool SamePorts(VisualNode left, VisualNode right) =>
        left.Ports.Select(p => (p.Id, p.Type, p.IsOutput)).SequenceEqual(right.Ports.Select(p => (p.Id, p.Type, p.IsOutput)));

    private static bool IsCompute(VisualNode node) => node.Kind is "ShaderCompute" or "ShaderComputeBuffer";

    private HashSet<Guid> Dependencies(VisualNode[] roots, bool stopAtResource)
    {
        var seen = new HashSet<Guid>();
        var pending = new Stack<VisualNode>(roots);
        while (pending.TryPop(out var node))
        {
            if (!seen.Add(node.Id) || stopAtResource && IsCompute(node) && node != roots[0])
            {
                continue;
            }
            foreach (var edge in incoming[node.Id])
            {
                pending.Push(nodes[edge.From]);
            }
        }
        return seen;
    }

    private string Header() => string.Concat(declarations.Values) +
        string.Concat(functions.Select(pair => $"#line 1 \"script-{pair.Key:N}.hlsl\"\n{pair.Value}\n"));

    private string Declare(string name, string type, string meta = "")
    {
        declarations.TryAdd(name, $"{meta}{type} {name};\n");
        return name;
    }

    private string ResourceName(VisualNode node)
    {
        var name = node.Settings.GetValueOrDefault("Resource", $"nv_state_{node.Id:N}");
        if (!ShaderGraphs.Identifier(name) || reserved.Contains(name) || name.StartsWith("previous_", StringComparison.Ordinal))
        {
            throw ShaderGraphs.Error(node, "ShaderGraphProperty", name);
        }
        return name;
    }

    private int Dimension(VisualNode node, string port)
    {
        var number = NodeInputs.Value(node, port);
        if (inputs.ContainsKey((node.Id, port)) || number <= 0 || number > int.MaxValue || number != Math.Truncate(number))
        {
            throw ShaderGraphs.Error(node, "ShaderGraphDimension", port);
        }
        return (int)number;
    }

    private static string Literal(double value)
    {
        if (!float.IsFinite((float)value))
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        var text = ((float)value).ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }

    private static string HlslType(string type) => type switch
    {
        "Number" => "float",
        "Vector2" => "float2",
        "Vector3" => "float3",
        "Vector4" => "float4",
        "Texture2D" => "Texture2D<float4>",
        "StructuredBuffer" => "StructuredBuffer<float4>",
        _ => throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"))
    };

    private string Property(VisualNode node)
    {
        var port = node.Ports.Single();
        var name = ShaderGraphs.UniformName(node);
        var label = node.Label.Replace('"', ' ').ReplaceLineEndings(" ");
        var value = port.Type switch
        {
            "Number" => Literal(port.DefaultValue ?? 0),
            "Vector2" => $"({Literal(port.VectorDefaultValue?.X ?? 0)},{Literal(port.VectorDefaultValue?.Y ?? 0)})",
            "Vector3" or "Vector4" => VectorDefault(node, port.Type == "Vector3" ? 3 : 4),
            _ => ""
        };
        var widget = node.Settings.GetValueOrDefault("Widget", port.Type switch
        {
            "Vector4" => "color",
            "Texture2D" => "Texture2D",
            "Number" when port.Minimum.HasValue || port.Maximum.HasValue => "range",
            _ => HlslType(port.Type)
        });
        if (!ShaderGraphs.Identifier(widget))
        {
            throw ShaderGraphs.Error(node, "ShaderGraphProperty", widget);
        }
        var group = node.Settings.GetValueOrDefault("Group", "").Replace('"', ' ').ReplaceLineEndings(" ");
        var meta = $"// @group \"{group}\"\n// @{widget} \"{label}\"";
        if (value.Length > 0)
        {
            meta += " default=" + value;
        }
        if (port.Minimum is { } min)
        {
            meta += " min=" + Literal(min);
        }
        if (port.Maximum is { } max)
        {
            meta += " max=" + Literal(max);
        }
        return Declare(name, HlslType(port.Type), meta + "\n");
    }

    private static string VectorDefault(VisualNode node, int width)
    {
        if (!node.Settings.TryGetValue("Default", out var text))
        {
            return width == 3 ? "(0,0,0)" : "(0,0,0,1)";
        }
        var parts = text.Trim('(', ')').Split(',');
        if (parts.Length != width || parts.Any(p => !float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture,
            out var value) || !float.IsFinite(value)))
        {
            throw ShaderGraphs.Error(node, "ShaderGraphInput", text);
        }
        return $"({string.Join(',', parts.Select(p => p.Trim()))})";
    }
}
