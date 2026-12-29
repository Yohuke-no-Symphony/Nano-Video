using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

// 从同一版本的图、共享样式和材质生成缺省值。帧求值不再解析文件或编译着色器。
internal sealed class FramePropertySet
{
    private readonly Dictionary<PropertyReference, PropertyValue> values = [];
    private readonly HashSet<Guid> reflectedMaterials = [];
    private readonly Func<DriverSignal, PropertyValue?>? music;
    private volatile ComponentFrame? latest;

    public FramePropertySet(ProjectDocument document, IReadOnlyDictionary<Guid, MaterialAsset>? materials = null,
        IReadOnlyDictionary<Guid, MaterialProgram>? compiled = null, Func<DriverSignal, PropertyValue?>? music = null)
    {
        this.music = music;
        Sequence = document.Sequence;
        foreach (var clip in Sequence.Tracks.SelectMany(t => t.Clips))
        {
            if (clip.Text is null && clip.Shape is null && clip.Mask is null)
            {
                continue;
            }
            var resolved = clip.Text is { } text ? clip with { Text = TextStyles.Resolve(text, document.Resources) } : clip;
            foreach (var key in LayerChannels.Properties(resolved))
            {
                values[new(clip.Id, key)] = key is "ShadowOffset" or "MaskOffset"
                    ? new(LayerChannels.VectorValue(resolved, key)) : new(LayerChannels.Value(resolved, key));
            }
        }
        foreach (var effect in ProjectReferences.Effects(Sequence))
        {
            if (effect.Material is { } instance)
            {
                var program = compiled?.GetValueOrDefault(instance.MaterialId);
                if (program is not null)
                {
                    reflectedMaterials.Add(effect.Id);
                    foreach (var parameter in program.Properties.Where(p => p.IsNumeric))
                    {
                        Set(parameter.Name, parameter.Defaults);
                    }
                }
                if (materials?.GetValueOrDefault(instance.MaterialId) is { } material)
                {
                    foreach (var (key, data) in material.Values)
                    {
                        if (program is null || program.AcceptsNumeric(key, data.Length))
                        {
                            Set(key, data);
                        }
                    }
                }
                if (program is null)
                {
                    // 离线或尚未编译时仍允许访问已有参数。编译后仅反射出的类型可以作为新驱动的来源。
                    foreach (var (key, scalar) in effect.Parameters)
                    {
                        values[new(effect.Id, key)] = scalar;
                    }
                    foreach (var (key, vector) in effect.VectorParameters)
                    {
                        values[new(effect.Id, key)] = vector;
                    }
                }
                continue;
            }
            var graph = document.Graphs.FirstOrDefault(g => g.Id == effect.GraphId)
                ?? TransitionPresets.All.FirstOrDefault(g => g.Id == effect.GraphId);
            if (graph is null)
            {
                continue;
            }
            foreach (var node in graph.Graph.Nodes.Where(n => n.Kind == "EffectInput" && n.Ports.Length > 0))
            {
                var port = node.Ports[0];
                var reference = new PropertyReference(effect.Id, node.Id.ToString("N"));
                if (port.Type == "Number")
                {
                    values[reference] = port.DefaultValue ?? 0;
                }
                else if (port.Type == "Vector2")
                {
                    values[reference] = port.VectorDefaultValue ?? default;
                }
            }

            void Set(string key, float[] data)
            {
                if (data.Length is >= 1 and <= 4)
                {
                    values[new(effect.Id, key)] = PropertyValue.From(data);
                }
            }
        }
    }

    private FramePropertySet(FramePropertySet source, TimelineSequence sequence)
    {
        Sequence = sequence;
        values = source.values;
        reflectedMaterials = source.reflectedMaterials;
        music = source.music;
    }

    public FramePropertySet LiveInput(PropertyReference address) => DriverBake.CanRestore(Sequence, address)
        ? new(this, DriverBake.Restore(Sequence, address)) : this;

    public TimelineSequence Sequence { get; }

    public IReadOnlyDictionary<PropertyReference, PropertyValue> Defaults => values;

    public PropertyValue? Default(PropertyReference reference) =>
        values.TryGetValue(reference, out var value) ? value : null;

    public ComponentFrame? Latest => latest;

    public PropertyFrame At(double seconds, Func<DriverSignal, PropertyValue?>? signals = null)
    {
        var ready = latest;
        if (signals is null && ready is not null && Math.Abs(seconds - ready.Time) < 1e-8)
        {
            return Read(ready);
        }
        return new(Sequence, seconds, Default, signals ?? music, reflectedMaterials: reflectedMaterials);
    }

    internal PropertyFrame Publish(ComponentFrame frame)
    {
        latest = frame;
        return Read(frame);
    }

    private PropertyFrame Read(ComponentFrame frame) =>
        new(Sequence, frame.Time, Default, signal => frame.Read(signal) ?? music?.Invoke(signal), frame.Inactive, reflectedMaterials);
}
