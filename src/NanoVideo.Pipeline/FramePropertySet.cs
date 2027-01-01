using System.Collections.Immutable;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

// Builds defaults from the same revision of graphs, shared styles and materials. Frame evaluation requires no file parsing or shader compilation.
internal sealed class FramePropertySet
{
    private readonly Dictionary<PropertyReference, PropertyValue> values = [];
    private readonly HashSet<Guid> reflectedMaterials = [];
    private readonly Dictionary<Guid, ImmutableArray<ComponentMaterial>> slots = [];
    private readonly Func<DriverSignal, PropertyValue?>? music;
    private volatile ComponentFrame? latest;
    private readonly PreviewResults<ComponentFrame> recorded = new(frame => frame.Time);
    private readonly Dictionary<Guid, LogicBinding> logic;

    public FramePropertySet(ProjectDocument document, IReadOnlyDictionary<Guid, MaterialAsset>? materials = null,
        IReadOnlyDictionary<Guid, MaterialProgram>? compiled = null, Func<DriverSignal, PropertyValue?>? music = null,
        TimelineEngine? timeline = null, FramePropertySet? sameGraphs = null)
    {
        this.music = music;
        Sequence = document.Sequence;
        logic = LogicBinding.Compile(document, timeline, sameGraphs?.logic);
        foreach (var track in Sequence.Tracks)
        {
            if (track.Components.Length > 0)
            {
                RegisterMaterials(track.Id, track.Effects);
            }
        }
        foreach (var clip in Sequence.Tracks.SelectMany(t => t.Clips))
        {
            if (clip.Components.Length > 0)
            {
                RegisterMaterials(clip.Id, clip.Effects);
            }
            if (clip.CompositionId is { } id && document.Timelines.FirstOrDefault(t => t.Id == id) is { } child)
            {
                foreach (var input in child.Sequence.Blackboard.Variables)
                {
                    if (input.IsPublic && input.Numeric &&
                        clip.BlackboardInputs.GetValueOrDefault(input.Id, input.DefaultValue).Value is { } number)
                    {
                        values[new(clip.Id, TimelineBlackboard.Key(input.Id))] = number;
                    }
                }
            }
            if (!LayerChannels.HasLayout(clip) && clip.Mask is null)
            {
                continue;
            }
            var resolved = clip.Text is { } text ? clip with { Text = TextStyles.Resolve(text, document.Resources) } : clip;
            foreach (var key in LayerChannels.Properties(resolved))
            {
                values[new(clip.Id, key)] = LayerChannels.IsVector(key)
                    ? new(LayerChannels.VectorValue(resolved, key, document)) : new(LayerChannels.Value(resolved, key));
            }
        }
        foreach (var effect in ProjectReferences.Effects(Sequence))
        {
            foreach (var parameter in ComponentCatalog.Get(effect.Role).Parameters)
            {
                values[new(effect.Id, parameter.Key)] = parameter.Default;
            }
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
                    // Keep existing parameters accessible while offline or before compilation. After compilation, only reflected types can supply new drivers.
                    foreach (var (key, scalar) in effect.Parameters)
                    {
                        values[new(effect.Id, key)] = scalar;
                    }
                    foreach (var (key, vector) in effect.VectorParameters)
                    {
                        values[new(effect.Id, key)] = vector;
                    }
                    foreach (var (key, value) in effect.ExtendedParameters ?? [])
                    {
                        values[new(effect.Id, key)] = value;
                    }
                }
                if (!effect.UsesGraph)
                {
                    continue;
                }
            }
            var graph = document.Graphs.FirstOrDefault(g => g.Id == effect.GraphId)
                ?? (effect.Role == EffectRole.VisualEffect ? VfxPresets.All : TransitionPresets.All)
                    .FirstOrDefault(g => g.Id == effect.GraphId);
            if (graph is null)
            {
                continue;
            }
            foreach (var node in graph.Graph.Nodes)
            {
                if (GraphInputDefaults.TryGet(node, out var value))
                {
                    values[new(effect.Id, node.Id.ToString("N"))] = value;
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

    private void RegisterMaterials(Guid owner, EffectInstance[] effects)
    {
        // Disabled slots retain their index so toggling one cannot redirect a script to a sibling.
        var entries = effects.Where(e => e.Material is not null || e.Role == EffectRole.ShaderGraph && e.UsesGraph)
            .Select(e => new ComponentMaterial(e.Id, e.Material?.MaterialId ?? e.GraphId, e.Role,
                e.Enabled && !e.MissingDependency)).ToImmutableArray();
        if (!entries.IsEmpty)
        {
            slots.Add(owner, entries);
        }
    }

    public ImmutableArray<ComponentMaterial> Materials(Guid owner) => slots.GetValueOrDefault(owner, []);

    private FramePropertySet(FramePropertySet source, TimelineSequence sequence)
    {
        Sequence = sequence;
        values = source.values;
        reflectedMaterials = source.reflectedMaterials;
        slots = source.slots;
        music = source.music;
        logic = source.logic;
    }

    public FramePropertySet LiveInput(PropertyReference address) => DriverBake.CanRestore(Sequence, address)
        ? new(this, DriverBake.Restore(Sequence, address)) : this;

    public TimelineSequence Sequence { get; }
    internal bool HasLogic => logic.Count > 0;
    internal Guid SimulationVersion { get; } = Guid.NewGuid();

    public IReadOnlyDictionary<PropertyReference, PropertyValue> Defaults => values;

    public PropertyValue? Default(PropertyReference reference) =>
        values.TryGetValue(reference, out var value) ? value : null;

    public ComponentFrame? Latest => latest is { Error: null } ready ? ready : null;
    public ComponentFrame? LatestEvaluation => latest;

    internal ComponentFrame? EvaluationAt(VideoTime seconds) =>
        latest is { } frame && Math.Abs(frame.Time - seconds) < 1e-8 ? frame : recorded.Find(seconds);

    internal void RecordEvaluation(ComponentFrame frame, bool recording)
    {
        if (recording)
        {
            recorded.Remember(frame);
        }
        else
        {
            recorded.Clear();
        }
        latest = frame;
    }

    public PropertyFrame At(VideoTime seconds, Func<DriverSignal, PropertyValue?>? signals = null,
        FrameContext? context = null, CancellationToken token = default, double? eventWindow = null) =>
        At(seconds, out _, signals, context, token, eventWindow);

    internal PropertyFrame At(VideoTime seconds, out ComponentFrame? components, Func<DriverSignal, PropertyValue?>? signals = null,
        FrameContext? context = null, CancellationToken token = default, double? eventWindow = null)
    {
        components = signals is null ? EvaluationAt(seconds) : null;
        if (components is { Error: null } ready)
        {
            return Read(ready, context, token, eventWindow);
        }
        return CreateFrame(seconds, signals ?? music, null, context, token, eventWindow);
    }

    internal PropertyFrame Publish(ComponentFrame frame, FrameContext? context = null, CancellationToken token = default,
        bool recording = false)
    {
        token.ThrowIfCancellationRequested();
        RecordEvaluation(frame, recording);
        return Read(frame, context, token);
    }

    internal PropertyFrame Read(ComponentFrame frame, FrameContext? context = null, CancellationToken token = default,
        double? eventWindow = null) =>
        CreateFrame(frame.Time, signal => frame.Read(signal) ?? music?.Invoke(signal), frame.Inactive, context, token,
            eventWindow, frame.MaterialWrites);

    private PropertyFrame CreateFrame(VideoTime seconds, Func<DriverSignal, PropertyValue?>? signals, IReadOnlySet<Guid>? inactive,
        FrameContext? context, CancellationToken token, double? eventWindow, ILookup<Guid, MaterialParameterWrite>? writes = null)
    {
        if (logic.Count == 0)
        {
            return new(Sequence, seconds, Default, signals, inactive, reflectedMaterials) { MaterialWrites = writes };
        }
        var bypass = inactive is null ? [] : new HashSet<Guid>(inactive);
        foreach (var (id, binding) in logic)
        {
            if (!binding.Active(seconds))
            {
                bypass.Add(id);
            }
        }
        Dictionary<(Guid Id, string Output), PropertyValue> sampled = [];
        PropertyFrame frame = null!;
        PropertyValue? Resolve(DriverSignal signal)
        {
            if (signal.Driver.ControllerId is not { } id || !logic.TryGetValue(id, out var binding))
            {
                return signals?.Invoke(signal);
            }
            var key = (id, signal.Driver.Output);
            if (!sampled.TryGetValue(key, out var result))
            {
                result = binding.Read(frame, key.Output, context, token, eventWindow);
                sampled.Add(key, result);
            }
            return result;
        }
        frame = new(Sequence, seconds, Default, Resolve, bypass, reflectedMaterials) { MaterialWrites = writes };
        return frame;
    }
}
