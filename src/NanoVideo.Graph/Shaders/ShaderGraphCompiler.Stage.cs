using System.Text;
using NanoVideo.Core.Graph;

namespace NanoVideo.Graph;

internal sealed partial class ShaderGraphCompiler
{
    private string Generate(VisualNode root)
    {
        var vertex = root.Kind == "ShaderVertex";
        var compute = IsCompute(root);
        var buffer = root.Kind == "ShaderComputeBuffer";
        var body = new StringBuilder();
        if (compute)
        {
            body.AppendLine(buffer ? "[numthreads(64, 1, 1)]" : "[numthreads(8, 8, 1)]");
            body.AppendLine("void CSMain(uint3 nv_tid : SV_DispatchThreadID)\n{");
            if (buffer)
            {
                Declare("elementCount", "uint");
                body.AppendLine("    if (nv_tid.x >= elementCount) return;");
                body.AppendLine("    uint nv_id = nv_tid.x;");
                body.AppendLine("    float2 nv_uv = float2((nv_id + 0.5) / elementCount, 0.5);");
            }
            else
            {
                Declare("resolution", "float2");
                body.AppendLine("    if (any(nv_tid.xy >= uint2(resolution))) return;");
                body.AppendLine("    uint nv_id = nv_tid.y * (uint)resolution.x + nv_tid.x;");
                body.AppendLine("    float2 nv_uv = (nv_tid.xy + 0.5) / resolution;");
            }
        }
        else if (vertex)
        {
            body.AppendLine("float4 VSMain(float2 nv_pos : POSITION, float2 nv_uv : TEXCOORD0, uint nv_id : SV_VertexID, out float2 nv_tex : TEXCOORD0) : SV_Position\n{");
        }
        else
        {
            body.AppendLine("float4 PSMain(float4 nv_pos : SV_Position, float2 nv_uv : TEXCOORD0) : SV_Target\n{");
        }

        expressions.Clear();
        var active = Dependencies([root], true);
        var used = asset.Graph.Connections.Where(e => active.Contains(e.To) && (e.To == root.Id || !IsCompute(nodes[e.To])))
            .Select(edge => (edge.From, edge.Output)).ToHashSet();
        foreach (var node in ordered.Where(n => active.Contains(n.Id) && n != root))
        {
            foreach (var port in node.Ports.Where(p => p.IsOutput))
            {
                var components = NodeInputs.Components(node, port);
                if (!used.Contains((node.Id, port.Id)) && !components.Any(p => used.Contains((node.Id, p.Id))))
                {
                    continue;
                }
                var expression = Emit(node, port, root);
                if (port.Type is not ("Texture2D" or "StructuredBuffer"))
                {
                    var name = $"nv_v_{node.Id:N}_{port.Id}";
                    body.AppendLine($"#line 1 \"node-{node.Id:N}.hlsl\"");
                    body.AppendLine($"    {HlslType(port.Type)} {name} = {expression};");
                    expression = name;
                }
                expressions[(node.Id, port.Id)] = expression;
                if (components.Length != 0)
                {
                    expressions[(node.Id, components[0].Id)] = expression + ".x";
                    expressions[(node.Id, components[1].Id)] = expression + ".y";
                }
            }
        }
        body.AppendLine($"#line 1 \"node-{root.Id:N}.hlsl\"");
        if (vertex)
        {
            body.AppendLine($"    nv_tex = {Input(root, "uv", "nv_uv")};");
            body.AppendLine($"    return float4({Input(root, "position", "nv_pos")}, 0, 1);");
        }
        else if (compute)
        {
            var index = buffer ? "nv_id" : "nv_tid.xy";
            body.AppendLine($"    {ResourceName(root)}[{index}] = {Input(root, "color")};");
        }
        else
        {
            body.AppendLine($"    return {Input(root, "color")};");
        }
        return body.AppendLine("}").ToString();
    }

    private string Input(VisualNode node, string id, string? fallback = null)
    {
        if (inputs.TryGetValue((node.Id, id), out var wire))
        {
            return expressions[(wire.From, wire.Output)];
        }
        var port = node.Ports.Single(p => !p.IsOutput && p.Id == id);
        if (port.Type == "Number")
        {
            return fallback is not null && !node.Settings.ContainsKey(id) ? fallback : Literal(NodeInputs.Value(node, id));
        }
        if (port.Type == "Vector2")
        {
            var value = NodeInputs.Vector(node, id);
            var axes = NodeInputs.Components(node, port);
            string Axis(string axis, double number, string member)
            {
                if (inputs.TryGetValue((node.Id, axis), out var edge))
                {
                    return expressions[(edge.From, edge.Output)];
                }
                return fallback is not null && !node.Settings.ContainsKey(axis) ? fallback + "." + member : Literal(number);
            }
            return $"float2({Axis(axes[0].Id, value.X, "x")}, {Axis(axes[1].Id, value.Y, "y")})";
        }
        return fallback ?? throw ShaderGraphs.Error(node, "ShaderGraphInput", id);
    }

    private string Emit(VisualNode node, NodePort port, VisualNode stage)
    {
        string Read(string id) => Input(node, id);
        string Index()
        {
            if (stage.Kind != "ShaderPixel")
            {
                return "nv_id";
            }
            Declare("resolution", "float2");
            return "((uint)nv_pos.y * (uint)resolution.x + (uint)nv_pos.x)";
        }
        switch (node.Kind)
        {
            case "GraphInput": return Property(node);
            case "BlackboardRead": return Property(nodes[node.BlackboardInputId!.Value]);
            case "Number": return Read("value");
            case "VectorRelay": return Read("value");
            case "Math": return MathExpression(node, Read("a"), Read("b"));
            case "CombineVector2": return $"float2({Read("x")}, {Read("y")})";
            case "SplitVector2": return Read("value") + "." + port.Id;
            case "ShaderUV": return "nv_uv";
            case "ShaderPosition":
                return stage.Kind == "ShaderVertex" ? "nv_pos" : "(nv_uv * float2(2, -2) + float2(-1, 1))";
            case "ShaderTime": return Declare(port.Id, "float");
            case "ShaderTextTiming" or "ShaderTextCue" or "ShaderTextCueProgress" or "ShaderTextCueEvent" or
                "ShaderTextCueRange" or "ShaderTextCueMap":
                return TextExpression(node, port.Id);
            case "ShaderResolution": return Declare("resolution", "float2");
            case "ShaderTexture": return Declare("inputLayer", "Texture2D<float4>");
            case "ShaderTextureB": return Declare("inputLayerB", "Texture2D<float4>");
            case "ShaderSample":
                var sampler = node.Settings.GetValueOrDefault("Sampler", "linearSampler");
                if (!ShaderGraphs.Identifier(sampler) || uniforms.ContainsKey(sampler))
                {
                    throw ShaderGraphs.Error(node, "ShaderGraphProperty", sampler);
                }
                Declare(sampler, "SamplerState");
                return $"{Read("texture")}.SampleLevel({sampler}, {Input(node, "uv", "nv_uv")}, 0)";
            case "ShaderIndex": return Index();
            case "ShaderBufferRead": return $"{Read("buffer")}[(uint)({Input(node, "index", Index())})]";
            case "ShaderCompute":
            case "ShaderComputeBuffer": return Declare(ResourceName(node), HlslType(port.Type));
            case "ShaderHistory":
            case "ShaderBufferHistory":
                var kind = node.Kind == "ShaderHistory" ? "ShaderCompute" : "ShaderComputeBuffer";
                var name = node.Settings.GetValueOrDefault("Resource");
                var target = name is not null && resources.TryGetValue(name, out var id) ? nodes[id] :
                    name is null && stage.Kind == kind ? stage : null;
                if (target?.Kind != kind)
                {
                    throw ShaderGraphs.Error(node, "ShaderGraphInput", name ?? kind);
                }
                return Declare("previous_" + ResourceName(target), HlslType(port.Type));
            case "ShaderVector3": return $"float3({Read("x")}, {Read("y")}, {Read("z")})";
            case "ShaderVector4": return $"float4({Read("x")}, {Read("y")}, {Read("z")}, {Read("w")})";
            case "ShaderPackColor": return $"float4({Read("rgb")} * {Read("alpha")}, {Read("alpha")})";
            case "ShaderSplit": return Read("color") + "." + port.Id;
            case "ShaderAdd": return Read("a") + " + " + Read("b");
            case "ShaderMultiply": return Read("a") + " * " + Read("b");
            case "ShaderLerp": return $"lerp({Read("a")}, {Read("b")}, {Read("t")})";
            case "ShaderOffset": return Read("position") + " + " + Read("offset");
            case "ShaderScale": return Read("vector") + " * " + Read("scale");
            case "ShaderFunction": return FunctionCall(node);
            default: throw ShaderGraphs.Error(node, "ShaderGraphStage");
        }
    }

    private string FunctionCall(VisualNode node)
    {
        var code = FunctionSource(node, source);
        var entry = node.Settings["Function"];
        var scriptId = node.ScriptId ?? node.Id;
        if (!functions.ContainsValue(code))
        {
            functions.TryAdd(scriptId, code);
        }
        return $"{entry}({string.Join(", ", node.Ports.Where(p => !p.IsOutput).Select(p => Input(node, p.Id)))})";
    }

    internal static string FunctionSource(VisualNode node, Func<Guid, string>? source)
    {
        var entry = node.Settings.GetValueOrDefault("Function", "");
        try
        {
            var code = node.ScriptId is { } id ? source?.Invoke(id) : node.Source;
            if (string.IsNullOrEmpty(code) || !SamePorts(node, ShaderGraphs.Function(node, code, entry)))
            {
                throw ShaderGraphs.Error(node, "ShaderFunctionSignature", entry);
            }
            return code;
        }
        catch (InvalidDataException error)
        {
            error.Data["NodeId"] = node.Id;
            if (node.ScriptId is { } scriptId)
            {
                error.Data["ScriptId"] = scriptId;
            }
            throw;
        }
    }

    private static string MathExpression(VisualNode node, string a, string b) => NodeInputs.Operation(node) switch
    {
        "Add" => $"{a} + {b}",
        "Subtract" => $"{a} - {b}",
        "Multiply" => $"{a} * {b}",
        "Divide" => $"{a} / {b}",
        "Modulo" => $"fmod({a}, {b})",
        "Power" => $"pow({a}, {b})",
        "Min" => $"min({a}, {b})",
        "Max" => $"max({a}, {b})",
        "Ceiling" => $"ceil({a})",
        "Sin" or "Cos" or "Tan" or "Abs" or "Floor" or "Round" or "Sqrt" =>
            $"{NodeInputs.Operation(node).ToLowerInvariant()}({a})",
        _ => throw ShaderGraphs.Error(node, "GraphInvalidOption")
    };
}
