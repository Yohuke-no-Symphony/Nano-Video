using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>A particle graph compiled once. Public parameters and regular nodes evaluate by time. Only custom force field branches run per particle.</summary>
public sealed class VfxProgram
{
    private readonly FlowProgram<VfxSettings> main;
    private readonly Dictionary<Guid, FlowProgram<VfxSettings>> fields;
    private readonly bool timeDependent;
    private readonly VisualNode? eventSource;

    internal VfxProgram(NodeGraph graph, FlowProgram<VfxSettings> flow)
    {
        Nodes = flow.Nodes;
        fields = Nodes.Where(n => n.Kind == "VfxField").ToDictionary(n => n.Id,
            n => new FlowProgram<VfxSettings>(graph, n.Id));
        main = fields.Count == 0 ? flow : new(graph with
        {
            Connections = graph.Connections.Where(edge => !fields.ContainsKey(edge.To)).ToArray()
        });
        if (main.Nodes.Any(node => node.Kind == "VfxParticle"))
        {
            throw new InvalidDataException(LanguageCatalog.Get("VfxInvalidField"));
        }
        UsesContentMask = Nodes.Any(n => n.Kind is "VfxImageMask" or "VfxTextOutline" && flow.InputNode(n, "mask") is null);
        var clocks = Nodes.Where(n => n.Kind is "Time" or "Beat" or "Oscillator" or "Pulse" or
            "VfxField" or "VfxBeat" or "VfxMarker" or "VfxNote").ToArray();
        timeDependent = clocks.Length != 0;
        // Branch inputs may be inactive. Only read an unconditional, single event stream ahead of the graph.
        if (!Nodes.Any(n => n.Kind == "Branch"))
        {
            eventSource = clocks switch
            {
                [{ Kind: "VfxMarker" } marker] => marker,
                [{ Kind: "VfxNote" } note] when main.InputNode(note, "notes") is { Kind: "Midi" or "EffectInput" } midi => midi,
                _ => null
            };
        }
    }

    public VisualNode[] Nodes { get; }
    public bool UsesContentMask { get; }

    /// <summary>Binds the current snapshot. Reuses invariant parameters, including silent steps between isolated event triggers.</summary>
    public Func<double, VfxSettings> Bind(VfxInputs inputs)
    {
        if (inputs.Value is not null || inputs.Instance?.Curves.Length > 0)
        {
            return time => Evaluate(time, inputs);
        }
        if (eventSource is { } source)
        {
            var count = source.Kind == "VfxMarker" ? inputs.Markers : inputs.Notes;
            VfxSettings? silent = null;
            return time =>
            {
                var events = count?.Invoke(source, Window(time).Previous, time) ?? 0;
                // Sample every interval exactly once, including initial, fractional and replayed steps.
                return events == 0 ? silent ??= Evaluate(time, inputs, 0) : Evaluate(time, inputs, events);
            };
        }
        if (timeDependent)
        {
            return time => Evaluate(time, inputs);
        }
        var settings = Evaluate(0, inputs);
        return _ => settings;
    }

    private static (long Index, double Previous) Window(VideoTime seconds)
    {
        var scaled = Math.BitIncrement(seconds * VfxSimulation.STEPS_PER_SECOND);
        var index = checked((long)Math.Floor(scaled));
        var previous = seconds == 0 ? double.NegativeInfinity :
            (seconds > index / (double)VfxSimulation.STEPS_PER_SECOND ? index : index - 1) / (double)VfxSimulation.STEPS_PER_SECOND;
        return (index, previous);
    }

    public VfxSettings Evaluate(VideoTime seconds, VfxInputs? inputs = null) => Evaluate(seconds, inputs ?? new(), null);

    private VfxSettings Evaluate(VideoTime seconds, VfxInputs inputs, int? eventCount)
    {
        var (index, previous) = Window(seconds);
        var frame = new FrameContext(index, new(VfxSimulation.STEPS_PER_SECOND))
        {
            AnimationSeconds = seconds, ClipSeconds = seconds, ClipSourceSeconds = seconds,
            MediaSeconds = seconds + inputs.TimeOffset
        };

        ValueTask Handle(FlowStep step, VfxParticle? particle)
        {
            var node = step.Node;
            var effect = inputs.Instance;
            double Number(string key)
            {
                var value = step.Number(key);
                var port = node.Ports.First(p => p.Id == key && !p.IsOutput);
                if (!double.IsFinite(value) || value < port.Minimum || value > port.Maximum)
                {
                    throw new InvalidDataException(LanguageCatalog.Format("VfxInvalidInput",
                        NodeLabels.Title(node), NodeLabels.Port(node, port)));
                }
                return value;
            }
            int Count(string key) => checked((int)Math.Floor(Number(key)));
            uint Channel(string key) => (uint)Math.Round(Number(key) * 255);
            VfxSettings Source(string key) => step.Input<VfxSettings?>(key, null)
                ?? throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"));
            switch (node.Kind)
            {
                case "EffectInput":
                    var key = node.Id.ToString("N");
                    var port = node.Ports[0];
                    var local = seconds + inputs.TimeOffset;
                    var value = port.Type is "Number" or "Vector2" ? inputs.Value?.Invoke(node, local) : null;
                    step.Set("value", port.Type switch
                    {
                        "Number" => value?.Scalar ?? AnimationCurve.Sample(effect?.Curves ?? [], key, local,
                            effect?.Parameters.GetValueOrDefault(key, port.DefaultValue ?? 0) ?? port.DefaultValue ?? 0),
                        "Vector2" => value?.Vector ?? AnimationCurve.SampleVector(effect?.Curves ?? [], key, local,
                            effect?.VectorParameters.GetValueOrDefault(key, port.VectorDefaultValue ?? default)
                                ?? port.VectorDefaultValue ?? default),
                        "Layer" or "Notes" => node,
                        _ => throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"))
                    });
                    break;
                case "Image":
                    step.Set("layer", node);
                    break;
                case "Midi":
                    step.Set("notes", node);
                    break;
                case "VfxBeat":
                    var bpm = Number("bpm");
                    var offset = Number("offset");
                    double Beats(double time) => time < offset || bpm == 0 ? 0 :
                        1 + Math.Floor(Math.BitIncrement((time - offset) * bpm / 60));
                    step.Set("events", Beats(seconds) - Beats(previous));
                    break;
                case "VfxMarker":
                    step.Set("events", (double)(eventCount ?? inputs.Markers?.Invoke(node, previous, seconds) ?? 0));
                    break;
                case "VfxNote":
                    var midi = step.Input<VisualNode?>("notes", null)
                        ?? throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"));
                    step.Set("events", (double)(eventCount ?? inputs.Notes?.Invoke(midi, previous, seconds) ?? 0));
                    break;
                case "VfxPoint" or "VfxRectangle" or "VfxCircle" or "VfxTextOutline" or "VfxImageMask":
                    var shape = node.Kind switch
                    {
                        "VfxRectangle" => VfxShape.Rectangle,
                        "VfxCircle" => VfxShape.Circle,
                        "VfxTextOutline" => VfxShape.TextOutline,
                        "VfxImageMask" => VfxShape.Mask,
                        _ => VfxShape.Point
                    };
                    var usesMask = shape is VfxShape.TextOutline or VfxShape.Mask;
                    var mask = usesMask ? step.Input<VisualNode?>("mask", null) : null;
                    step.Set("source", new VfxSettings
                    {
                        Shape = shape, Origin = step.Vector("origin"), Extent = step.Vector("extent"),
                        EmitterMask = usesMask && (mask is not null || inputs.Content is null) ? inputs.Mask?.Invoke(mask) : null,
                        Content = usesMask && mask is null ? inputs.Content : null
                    });
                    break;
                case "VfxEmit":
                    step.Set("spawn", Source("source") with
                    {
                        Rate = Number("rate"), Burst = Count("burst"), Capacity = Count("capacity"), Seed = Count("seed"),
                        Triggered = checked(Count("events") * Count("perEvent"))
                    });
                    break;
                case "VfxInitialize":
                    step.Set("particles", Source("spawn") with
                    {
                        Lifetime = Number("life"), LifetimeSpread = Number("lifeSpread"),
                        Velocity = step.Vector("velocity"), VelocitySpread = step.Vector("velocitySpread"),
                        Radius = Number("radius"), RadiusSpread = Number("radiusSpread")
                    });
                    break;
                case "VfxMotion":
                    step.Set("particles", Source("particles") with
                    {
                        Gravity = step.Vector("gravity"), Wind = step.Vector("wind"), Drag = Number("drag"),
                        Noise = Number("noise"), Frequency = Number("frequency"),
                        Force = step.Input<Func<VfxParticle, Vector2>?>("force", null)
                    });
                    break;
                case "VfxParticle" when particle is { } p:
                    step.Set("position", p.Position);
                    step.Set("velocity", p.Velocity);
                    step.Set("age", seconds - p.Born);
                    step.Set("progress", (seconds - p.Born) / p.Lifetime);
                    break;
                case "VfxField":
                    if (particle.HasValue)
                    {
                        step.Set("force", step.Vector("acceleration"));
                    }
                    else
                    {
                        var field = fields[node.Id];
                        Vector2 Force(VfxParticle item) => (Vector2)field.EvaluateAsync(frame, inputs.Duration,
                            "force", next => Handle(next, item)).GetAwaiter().GetResult()!;
                        step.Set("force", (Func<VfxParticle, Vector2>)Force);
                    }
                    break;
                case "VfxCollision":
                    step.Set("particles", Source("particles") with
                    {
                        Bounds = Number("bounds") >= .5, Restitution = Number("bounce"),
                        KillOnCollision = Number("kill") >= .5,
                        Collider = step.Input<VisualNode?>("mask", null) is { } image ? inputs.Mask?.Invoke(image) : null
                    });
                    break;
                case "VfxTrail":
                    step.Set("particles", Source("particles") with { TrailSeconds = Number("duration") });
                    break;
                case "VfxColor":
                    step.Set("color", Channel("alpha") << 24 | Channel("red") << 16 |
                        Channel("green") << 8 | Channel("blue"));
                    break;
                case "VfxDraw":
                    var color = step.Input("startColor", node.Color);
                    var texture = step.Input<VisualNode?>("texture", null);
                    step.Set("layer", Source("particles") with
                    {
                        Color = color, EndColor = step.Input("endColor", color & 0x00FFFFFFu),
                        EndScale = Number("endScale"), Glow = Number("glow"), Twinkle = Number("twinkle"),
                        TextureId = texture == null ? null : inputs.Texture?.Invoke(texture) ?? texture.AssetId,
                        Material = step.Input<MaterialInstance?>("material", null)
                    });
                    break;
                default:
                    throw new InvalidDataException(LanguageCatalog.Format("GraphUnknownNode", NodeLabels.Title(node)));
            }
            return ValueTask.CompletedTask;
        }

        return main.EvaluateAsync(frame, inputs.Duration, "layer", step => Handle(step, null))
            .GetAwaiter().GetResult() as VfxSettings ?? throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"));
    }
}
