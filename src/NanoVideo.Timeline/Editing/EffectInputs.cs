using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>按图输入节点的稳定标识写入特效实例。工程重载只更新当前时间线，内置转场由宿主提供预设。</summary>
public static class EffectInputs
{
    /// <summary>设置数值的实例基础值。已有关键帧仍优先于基础值。</summary>
    public static EffectInstance SetNumber(GraphAsset graph, EffectInstance instance, Guid inputId, double value)
    {
        if (InputType(graph, instance, inputId) != "Number")
        {
            throw new InvalidOperationException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        if (!double.IsFinite(value))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidNumber"));
        }
        return instance with { Parameters = new(instance.Parameters) { [inputId.ToString("N")] = value } };
    }

    public static ProjectDocument SetNumber(ProjectDocument project, Guid effectId, Guid inputId, double value,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => SetNumber(graph, instance, inputId, value));

    /// <summary>设置向量的实例基础值，保留该实例已有的分量曲线。</summary>
    public static EffectInstance SetVector(GraphAsset graph, EffectInstance instance, Guid inputId, Vector2 value)
    {
        if (InputType(graph, instance, inputId) != "Vector2")
        {
            throw new InvalidOperationException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        if (!value.IsFinite)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidNumber"));
        }
        return instance with { VectorParameters = new(instance.VectorParameters) { [inputId.ToString("N")] = value } };
    }

    public static ProjectDocument SetVector(ProjectDocument project, Guid effectId, Guid inputId, Vector2 value,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => SetVector(graph, instance, inputId, value));

    /// <summary>将音频、音符或图层输入绑定到一个来源。传入 null 恢复默认来源。</summary>
    public static EffectInstance Bind(GraphAsset graph, EffectInstance instance, Guid inputId, Guid? sourceId) =>
        Bind(graph, instance, inputId, sourceId, null);

    public static ProjectDocument Bind(ProjectDocument project, Guid effectId, Guid inputId, Guid? sourceId,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => Bind(graph, instance, inputId, sourceId, project));

    public static bool HasOverride(EffectInstance instance, Guid inputId)
    {
        var key = inputId.ToString("N");
        return instance.Parameters.ContainsKey(key) || instance.VectorParameters.ContainsKey(key) ||
            instance.Bindings.ContainsKey(key) ||
            instance.AdditionalBindings.ContainsKey(key) || instance.Curves.Any(curve => curve.Property == key);
    }

    /// <summary>清除该输入的基础值、来源和关键帧，恢复图定义的默认值。</summary>
    public static EffectInstance Reset(GraphAsset graph, EffectInstance instance, Guid inputId)
    {
        _ = InputType(graph, instance, inputId);
        var key = inputId.ToString("N");
        var parameters = new Dictionary<string, double>(instance.Parameters);
        parameters.Remove(key);
        var vectors = new Dictionary<string, Vector2>(instance.VectorParameters);
        vectors.Remove(key);
        return instance.Bind(key, null) with
        {
            Parameters = parameters,
            VectorParameters = vectors,
            Curves = instance.Curves.Where(curve => curve.Property != key).ToArray()
        };
    }

    public static ProjectDocument Reset(ProjectDocument project, Guid effectId, Guid inputId,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => Reset(graph, instance, inputId));

    private static ProjectDocument Change(ProjectDocument project, Guid effectId, IReadOnlyList<GraphAsset>? presets,
        Func<GraphAsset, EffectInstance, EffectInstance> edit)
    {
        var sequence = TimelineProperties.ChangeEffect(project.Sequence, effectId, instance =>
        {
            var graph = project.Graphs.FirstOrDefault(item => item.Id == instance.GraphId)
                ?? presets?.FirstOrDefault(item => item.Kind == GraphKind.Transition && item.Id == instance.GraphId)
                ?? throw new InvalidOperationException(LanguageCatalog.Get("GraphFileMissing"));
            return edit(graph, instance);
        });
        return project with { Sequence = sequence };
    }

    private static string InputType(GraphAsset graph, EffectInstance instance, Guid inputId)
    {
        var input = graph.Graph.Nodes.SingleOrDefault(node => node.Id == inputId);
        if (graph.Id == Guid.Empty || graph.Id != instance.GraphId || graph.Kind == GraphKind.Subgraph ||
            inputId == Guid.Empty || input is not { Kind: "GraphInput" } || input.Settings.ContainsKey("Role") ||
            input.Ports is not [{ Id: "value", IsOutput: true } port] ||
            port.Type is not ("Number" or "Vector2" or "Layer" or "Audio" or "Notes"))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        return port.Type;
    }

    private static EffectInstance Bind(GraphAsset graph, EffectInstance instance, Guid inputId, Guid? sourceId,
        ProjectDocument? project)
    {
        var kind = InputType(graph, instance, inputId) switch
        {
            "Audio" => AssetKind.Audio,
            "Notes" => AssetKind.Midi,
            "Layer" => AssetKind.Image,
            _ => throw new InvalidOperationException(LanguageCatalog.Get("GraphInvalidInterface"))
        };
        if (sourceId is { } id && (id == Guid.Empty || project is not null && !Accepts(project, kind, id)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidInputSource"));
        }
        return instance.Bind(inputId.ToString("N"), sourceId);
    }

    private static bool Accepts(ProjectDocument project, AssetKind kind, Guid id) =>
        project.Assets.Any(asset => asset.Id == id && SourceCompatibility.Accepts(kind, asset.Kind)) ||
        project.Sequence.Tracks.Any(track => track.Kind == TrackKind.Standard &&
            (track.Id == id || track.Clips.Any(clip => clip.Id == id && SourceCompatibility.Accepts(kind, clip))));
}
