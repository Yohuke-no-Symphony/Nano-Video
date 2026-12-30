using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Timeline;

/// <summary>Updates effect instances by stable graph input node ID. Project reload updates only the current timeline. The host supplies built-in transition presets.</summary>
public static class EffectInputs
{
    /// <summary>Sets the instance's numeric base value. Existing keyframes retain priority.</summary>
    public static EffectInstance SetValue(GraphAsset graph, EffectInstance instance, Guid inputId, PropertyValue value)
    {
        if (!value.IsValid)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidNumber"));
        }
        if (value.Count == 1)
        {
            return SetNumber(graph, instance, inputId, value.Scalar);
        }
        if (value.Count == 2)
        {
            return SetVector(graph, instance, inputId, value.Vector);
        }
        if (InputType(graph, instance, inputId) != (value.Count == 3 ? "Vector3" : "Vector4"))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        return instance with
        {
            ExtendedParameters = new(instance.ExtendedParameters ?? []) { [inputId.ToString("N")] = value }
        };
    }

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

    /// <summary>Sets the instance's base vector value and preserves existing component curves.</summary>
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

    public static ProjectDocument SetValue(ProjectDocument project, Guid effectId, Guid inputId, PropertyValue value,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => SetValue(graph, instance, inputId, value));

    public static ProjectDocument SetVector(ProjectDocument project, Guid effectId, Guid inputId, Vector2 value,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => SetVector(graph, instance, inputId, value));

    /// <summary>Binds an audio, note or layer input to one source. Pass null to restore the default.</summary>
    public static EffectInstance Bind(GraphAsset graph, EffectInstance instance, Guid inputId, Guid? sourceId) =>
        Bind(graph, instance, inputId, sourceId, null);

    public static ProjectDocument Bind(ProjectDocument project, Guid effectId, Guid inputId, Guid? sourceId,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => Bind(graph, instance, inputId, sourceId, project));

    public static bool HasOverride(EffectInstance instance, Guid inputId) => instance.OverridesInput(inputId);

    /// <summary>Restores inheritance only for the base value or media source. Preserves keyframes, drivers and baked intervals.</summary>
    public static EffectInstance RestoreDefault(GraphAsset graph, EffectInstance instance, Guid inputId)
    {
        _ = InputType(graph, instance, inputId);
        var key = inputId.ToString("N");
        var parameters = new Dictionary<string, double>(instance.Parameters);
        parameters.Remove(key);
        var vectors = new Dictionary<string, Vector2>(instance.VectorParameters);
        vectors.Remove(key);
        var extended = instance.ExtendedParameters is { } values ? new Dictionary<string, PropertyValue>(values) : null;
        extended?.Remove(key);
        return instance.Bind(key, null).Bind(inputId.ToString(), null) with
        {
            Parameters = parameters, VectorParameters = vectors,
            ExtendedParameters = extended is { Count: > 0 } ? extended : null
        };
    }

    /// <summary>Explicitly disconnects a media input or removes a numeric driver. Keeps baked data and original curves.</summary>
    public static EffectInstance ClearBinding(GraphAsset graph, EffectInstance instance, Guid inputId)
    {
        var key = inputId.ToString("N");
        if (InputType(graph, instance, inputId) is "Layer" or "Audio" or "Notes" or "Texture2D")
        {
            return instance.Bind(inputId.ToString(), null).Bind(key, Guid.Empty);
        }
        var drivers = new Dictionary<string, PropertyDriver[]>(instance.Drivers);
        drivers.Remove(key);
        return instance with { Drivers = drivers };
    }

    public static EffectInstance RemoveAnimation(GraphAsset graph, EffectInstance instance, Guid inputId)
    {
        _ = InputType(graph, instance, inputId);
        var key = inputId.ToString("N");
        return instance with { Curves = instance.Curves.Where(curve => curve.Property != key).ToArray() };
    }

    /// <summary>Resets the selected input completely, including its source, keyframes, drivers and baked data.</summary>
    public static EffectInstance Reset(GraphAsset graph, EffectInstance instance, Guid inputId)
    {
        var restored = RestoreDefault(graph, instance, inputId);
        var key = inputId.ToString("N");
        var drivers = new Dictionary<string, PropertyDriver[]>(instance.Drivers);
        var bakes = new Dictionary<string, PropertyBake[]>(instance.Bakes);
        drivers.Remove(key);
        bakes.Remove(key);
        return restored with
        {
            Drivers = drivers, Bakes = bakes,
            Curves = instance.Curves.Where(curve => curve.Property != key).ToArray()
        };
    }

    public static ProjectDocument RestoreDefault(ProjectDocument project, Guid effectId, Guid inputId,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => RestoreDefault(graph, instance, inputId));

    public static ProjectDocument ClearBinding(ProjectDocument project, Guid effectId, Guid inputId,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => ClearBinding(graph, instance, inputId));

    public static ProjectDocument RemoveAnimation(ProjectDocument project, Guid effectId, Guid inputId,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => RemoveAnimation(graph, instance, inputId));

    public static ProjectDocument Reset(ProjectDocument project, Guid effectId, Guid inputId,
        IReadOnlyList<GraphAsset>? presets = null) =>
        Change(project, effectId, presets, (graph, instance) => Reset(graph, instance, inputId));

    private static ProjectDocument Change(ProjectDocument project, Guid effectId, IReadOnlyList<GraphAsset>? presets,
        Func<GraphAsset, EffectInstance, EffectInstance> edit)
    {
        var sequence = TimelineProperties.ChangeEffect(project.Sequence, effectId, instance =>
        {
            var graph = project.Graphs.FirstOrDefault(item => item.Id == instance.GraphId)
                ?? presets?.FirstOrDefault(item => item.Id == instance.GraphId &&
                    (item.Kind == GraphKind.Transition || item.Kind == ComponentCatalog.Get(instance.Role).Graph))
                ?? throw new InvalidOperationException(LanguageCatalog.Get("GraphFileMissing"));
            return edit(graph, instance);
        });
        return project with { Sequence = sequence };
    }

    private static string InputType(GraphAsset graph, EffectInstance instance, Guid inputId)
    {
        var input = graph.Graph.Nodes.SingleOrDefault(node => node.Id == inputId);
        if (graph.Id == Guid.Empty || graph.Id != instance.GraphId || graph.Kind is GraphKind.Subgraph or GraphKind.ShaderSubgraph ||
            inputId == Guid.Empty || input is not { Kind: "GraphInput" } || input.Settings.ContainsKey("Role") ||
            input.Ports is not [{ Id: "value", IsOutput: true } port] ||
            port.Type is not ("Number" or "Vector2" or "Layer" or "Audio" or "Notes") &&
            !(graph.Kind != GraphKind.Vfx && port.Type is "Vector3" or "Vector4") &&
            !(graph.Kind == GraphKind.Shader && port.Type == "Texture2D"))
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
            "Layer" or "Texture2D" => AssetKind.Image,
            _ => throw new InvalidOperationException(LanguageCatalog.Get("GraphInvalidInterface"))
        };
        if (sourceId is { } id && (id == Guid.Empty || project is not null && !Accepts(project, kind, id)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidInputSource"));
        }
        return instance.Bind(inputId.ToString("N"), sourceId);
    }

    /// <summary>Checks only project declarations and the current timeline. The media probe determines whether videos contain audio.</summary>
    public static bool Accepts(ProjectDocument project, AssetKind kind, Guid id, bool allowTimeline = true) =>
        id != Guid.Empty && (project.Assets.Any(asset => asset.Id == id && SourceCompatibility.Accepts(kind, asset.Kind)) ||
        allowTimeline && project.Sequence.Tracks.Any(track => track.Kind == TrackKind.Standard &&
            (track.Id == id || track.Clips.Any(clip => clip.Id == id && SourceCompatibility.Accepts(kind, clip)))));
}
