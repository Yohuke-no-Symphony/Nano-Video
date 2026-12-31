using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Localization;
using NanoVideo.Rendering;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private readonly Dictionary<Guid, ShaderGraphProgram> shaderGraphs = [];
    private readonly Dictionary<Guid, Dictionary<string, string>> shaderUniforms = [];

    private string ShaderSource(Guid id)
    {
        var shader = file.Document.Scripts.FirstOrDefault(s => s.Id == id && s.Kind == "Shader" && !s.Missing)
            ?? throw new InvalidDataException($".hlsl: {id}");
        return ShaderIncludes.Expand(file.Document.Resources, shader.Path ?? "", shader.Source);
    }

    private ShaderGraphProgram ShaderGraph(Guid id)
    {
        if (!shaderGraphs.TryGetValue(id, out var compiled))
        {
            var graph = file.Document.Graphs.FirstOrDefault(g => g.Id == id && g.Kind == GraphKind.Shader)
                ?? throw new InvalidDataException(LanguageCatalog.Format("PipelineMissingEffect", id));
            compiled = ShaderGraphs.Compile(graph, ShaderSource, file.Document.Graphs);
            shaderGraphs.Add(id, compiled);
            shaderUniforms.Add(id, compiled.Uniforms.ToDictionary(pair => pair.Value.ToString("N"), pair => pair.Key));
        }
        return compiled;
    }

    private void LoadShaderGraphs(HashSet<Guid> referenced)
    {
        foreach (var effect in ProjectReferences.Effects(file.Document.Sequence).Where(e =>
            e.Enabled && !e.MissingDependency && e.Role == EffectRole.ShaderGraph && e.UsesGraph))
        {
            var compiled = ShaderGraph(effect.GraphId);
            if (!materialPasses.TryGetValue(effect.GraphId, out var program))
            {
                program = new MaterialProgram(compiled.Material, id => compiled.Sources[id]);
                materialPasses.Add(effect.GraphId, program);
                materials.Add(effect.GraphId, compiled.Material);
            }
            referenced.UnionWith(program.TextureBindings(ShaderInstance(effect)).Select(pair => pair.Value));
        }
    }

    private MaterialInstance ShaderInstance(EffectInstance effect)
    {
        var instance = new MaterialInstance(effect.GraphId);
        var graph = file.Document.Graphs.Single(g => g.Id == effect.GraphId);
        foreach (var node in GraphBlackboard.Inputs(graph.Graph).Where(node => node.Ports[0].Type == "Texture2D"))
        {
            var name = ShaderGraphs.UniformName(node);
            var id = effect.Bindings.GetValueOrDefault(node.Id.ToString("N"),
                effect.Bindings.GetValueOrDefault(name, node.AssetId ?? Guid.Empty));
            instance.SetTexture(name, id);
        }
        return instance;
    }

    private ValueTask<Action<SKCanvas>> RunShaderGraphAsync(EffectInstance effect, FrameContext frame, TimelineSample sample,
        double local, Action<SKCanvas> input, Action<SKCanvas>? second, CancellationToken token, float progress) =>
        MaterialLayer(ShaderInstance(effect), frame, input, second, token, progress, effect: effect,
            seconds: local - effect.Start, properties: sample.Properties,
            cueMap: raster => TextMap(frame, sample, effect, raster));
}
