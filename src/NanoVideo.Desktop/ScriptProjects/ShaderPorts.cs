using NanoVideo.Core.Graph;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.ScriptProjects;

internal static class ShaderPorts
{
    public static ScriptPort[] Describe(RuntimeEffectPass pass) => pass.VectorUniforms
        .Select(name => new ScriptPort(name, name, "Vector2", false, name)).ToArray();

    public static NodePort[] Resolve(RuntimeEffectPass pass, NodePort[] existing) =>
        Resolve(Describe(pass), existing, NodeCatalog.Create("Shader", 0, 0).Ports);

    public static NodePort[] Resolve(ScriptPort[] vectors, NodePort[] existing, IEnumerable<NodePort> fixedPorts)
    {
        var ports = fixedPorts.Where(port => !port.IsOutput).Concat(vectors.Select(port => port.ToNodePort()))
            .Concat(fixedPorts.Where(port => port.IsOutput));
        return ports.Select(port =>
            existing.FirstOrDefault(old => old.Id == port.Id && old.Type == port.Type && old.IsOutput == port.IsOutput)
                is { Name.Length: > 0 } old ? port with { Name = old.Name } : port).ToArray();
    }
}
