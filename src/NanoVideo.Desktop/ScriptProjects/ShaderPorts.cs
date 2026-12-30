using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.ScriptProjects;

internal static class ShaderPorts
{
    public static ScriptPort[] Describe(RuntimeEffectPass pass, string source = "") => ShaderProperty.Reflect(source, pass)
        .Where(p => p.Type is "float" or "int" or "uint" or "bool" or "float2" or "float3" or "float4")
        .Select(p => new ScriptPort(p.Name, p.Title, p.Defaults.Length == 1 ? "Number" : $"Vector{p.Defaults.Length}",
            false, p.Name, p.Defaults[0], p.Minimum, p.Maximum)
        {
            VectorDefaultValue = p.Type == "float2" && p.Defaults.Any(v => v != 0) ? new(p.Defaults[0], p.Defaults[1]) : null,
            ExtendedDefaultValue = p.Defaults.Length > 2 ? PropertyValue.From(p.Defaults) : null,
            Widget = p.Widget == p.Type ? null : p.Widget,
            Group = p.Group
        }).ToArray();

    public static NodePort[] Resolve(RuntimeEffectPass pass, NodePort[] existing, string source = "") =>
        Resolve(Describe(pass, source), existing, NodeCatalog.Create("Shader", 0, 0).Ports);

    public static NodePort[] Resolve(ScriptPort[] vectors, NodePort[] existing, IEnumerable<NodePort> fixedPorts)
    {
        var ports = fixedPorts.Where(port => !port.IsOutput).Concat(vectors.Select(port => port.IsNumericInput ? port.ToNodePort() with { DefaultValue = port.DefaultValue } : port.ToNodePort()))
            .Concat(fixedPorts.Where(port => port.IsOutput));
        return ports.Select(port =>
            existing.FirstOrDefault(old => old.Id == port.Id && old.Type == port.Type && old.IsOutput == port.IsOutput)
                is { Name.Length: > 0 } old ? port with { Name = old.Name } : port).ToArray();
    }
}
