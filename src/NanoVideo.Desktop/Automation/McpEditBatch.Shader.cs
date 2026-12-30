using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private static string ShaderSource(ProjectDocument document, Guid id)
    {
        var script = document.Scripts.SingleOrDefault(item => item.Id == id && item.Kind == "Shader" && !item.Missing)
            ?? throw Missing("scriptId", id);
        return ShaderIncludes.Expand(document.Resources, script.Path ?? "", script.Source);
    }

    private static VisualNode ShaderSettings(ProjectDocument document, GraphKind mode, VisualNode node, McpEditArguments input)
    {
        if (mode is not (GraphKind.Shader or GraphKind.ShaderSubgraph))
        {
            throw McpInputs.Invalid("shaderSettings");
        }
        string[] keys = node.Kind switch
        {
            "GraphInput" when node.Ports[0].Type == "Number" => ["name", "group", "widget", "minimum", "maximum"],
            "GraphInput" => ["name", "group", "widget"],
            "ShaderFunction" => ["scriptId", "function"],
            "ShaderSample" => ["sampler"],
            "ShaderCompute" or "ShaderComputeBuffer" or "ShaderHistory" or "ShaderBufferHistory" => ["resource"],
            _ => []
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var settings = new Dictionary<string, string>(node.Settings);
        foreach (var field in input.Data.EnumerateObject())
        {
            var key = field.Name;
            if (!keys.Contains(key) || !seen.Add(key))
            {
                throw McpInputs.Invalid(key);
            }
            if (key is "minimum" or "maximum" or "function" or "scriptId")
            {
                continue;
            }
            var value = input.String(key).Trim();
            var setting = char.ToUpperInvariant(key[0]) + key[1..];
            if (value.Length == 0)
            {
                settings.Remove(setting);
            }
            else
            {
                settings[setting] = value;
            }
        }
        if (seen.Count == 0)
        {
            throw McpInputs.Invalid("shaderSettings");
        }
        if (node.Kind == "ShaderFunction")
        {
            var id = input.MaybeId("scriptId") ?? node.ScriptId ?? throw McpInputs.Invalid("scriptId");
            var name = input.Optional("function") ?? settings.GetValueOrDefault("Function") ?? throw McpInputs.Invalid("function");
            return ShaderGraphs.Function(node with { ScriptId = id }, ShaderSource(document, id), name);
        }
        if (input.Has("minimum") || input.Has("maximum"))
        {
            var port = node.Ports[0];
            var minimum = input.Has("minimum") ? input.Number("minimum") : port.Minimum;
            var maximum = input.Has("maximum") ? input.Number("maximum") : port.Maximum;
            if (minimum > maximum)
            {
                throw McpInputs.Invalid("minimum");
            }
            node = node with { Ports = [port with { Minimum = minimum, Maximum = maximum }] };
        }
        return node with { Settings = settings };
    }
}
