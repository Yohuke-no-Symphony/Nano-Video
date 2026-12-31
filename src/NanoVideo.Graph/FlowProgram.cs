using System.Runtime.CompilerServices;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>Evaluates on demand from the target output. Variables are local to each frame. Only nodes depending on the current loop input rerun per iteration.</summary>
public sealed class FlowProgram<TLayer> where TLayer : class
{
    private readonly Guid sink;
    private readonly Dictionary<Guid, VisualNode> nodes;
    private readonly ILookup<Guid, Connection> incoming;
    private readonly Dictionary<Guid, HashSet<string>> loops = [];
    private readonly bool hasLoops;

    public FlowProgram(NodeGraph graph, Guid? target = null)
    {
        sink = target ?? graph.Nodes.FirstOrDefault(n => n.Kind == "Output")?.Id ?? Guid.Empty;
        incoming = graph.Connections.Concat(GraphCompiler.Bindings(graph.Nodes)).ToLookup(edge => edge.To);
        var used = GraphSchedule.Reachable(sink, incoming);
        var sorted = GraphCompiler.Order(graph, target is null, used);
        Nodes = sorted.Where(n => used.Contains(n.Id)).ToArray();
        nodes = Nodes.ToDictionary(n => n.Id);
        hasLoops = Nodes.Any(n => n.Kind == "For");
        foreach (var node in Nodes)
        {
            var required = new HashSet<string>();
            if (node.Kind == "LoopInput")
            {
                required.Add(NodeInputs.Name(node));
            }
            foreach (var edge in incoming[node.Id])
            {
                var body = node.Kind == "For" && edge.Input is "next" or "item";
                foreach (var variable in loops[edge.From])
                {
                    if (!body || variable != NodeInputs.Name(node))
                    {
                        required.Add(variable);
                    }
                }
            }
            loops.Add(node.Id, required);
        }
        if (!loops.TryGetValue(sink, out var missing))
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphTargetMissing"));
        }
        if (missing.Count > 0)
        {
            var names = Nodes.Where(node => node.Kind == "LoopInput" && missing.Contains(NodeInputs.Name(node)))
                .DistinctBy(NodeInputs.Name).Select(NodeLabels.Variable);
            throw new InvalidDataException(LanguageCatalog.Format("GraphLoopInputScope",
                string.Join(LanguageCatalog.Get("InspectorConnectionSeparator"), names)));
        }
    }

    public VisualNode[] Nodes { get; }

    public VisualNode? InputNode(VisualNode node, string port) =>
        incoming[node.Id].FirstOrDefault(c => c.Input == port) is { } wire ? nodes[wire.From] : null;

    public async ValueTask<object?> EvaluateAsync(FrameContext frame, VideoTime duration, string output,
        Func<FlowStep, ValueTask>? evaluate = null, Func<IReadOnlyList<TLayer>, TLayer>? compose = null,
        CancellationToken token = default, bool yieldLoops = true)
    {
        token.ThrowIfCancellationRequested();
        if (hasLoops && yieldLoops)
        {
            await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        }

        async ValueTask<FlowStep> Visit(Guid id, FlowScope scope)
        {
            token.ThrowIfCancellationRequested();
            while (scope.Parent is { } parent && !loops[id].Contains(scope.Name))
            {
                scope = parent;
            }
            if (scope.Values.TryGetValue(id, out var cached))
            {
                return cached;
            }
            if (!RuntimeHelpers.TryEnsureSufficientExecutionStack())
            {
                await Task.CompletedTask.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
            }
            var node = nodes[id];
            var step = new FlowStep(node);
            var edges = incoming[id];
            async ValueTask Read(Connection edge, FlowScope context)
            {
                var source = await Visit(edge.From, context).ConfigureAwait(false);
                step.Inputs[edge.Input] = source.Outputs.GetValueOrDefault(edge.Output);
            }
            foreach (var edge in edges)
            {
                if (node.Kind is "Branch" or "LayerBranch" && edge.Input != "condition" ||
                    node.Kind == "For" && edge.Input is "next" or "item")
                {
                    continue;
                }
                await Read(edge, scope).ConfigureAwait(false);
            }

            switch (node.Kind)
            {
                case "TextTiming" or "TextCue" or "TextCueProgress" or "TextCueEvent" or "TextCueRange":
                    TextNodes.Evaluate(step, frame);
                    break;
                case "Chapter":
                    step.Set("index", (double)frame.Chapter.Index);
                    step.Set("elapsed", frame.Chapter.ElapsedSeconds);
                    step.Set("duration", frame.Chapter.DurationSeconds);
                    step.Set("progress", frame.Chapter.Progress);
                    step.Set("active", frame.Chapter.Index >= 0 ? 1d : 0d);
                    break;
                case "Time":
                    step.Set("clipSeconds", frame.ClipSeconds);
                    step.Set("clipSourceSeconds", frame.ClipSourceSeconds);
                    step.Set("seconds", frame.TimeSeconds);
                    step.Set("timelineSeconds", frame.TimelineSeconds);
                    step.Set("sourceSeconds", frame.SourceSeconds);
                    step.Set("timelineProgress", frame.TimelineProgress);
                    step.Set("sourceProgress", frame.SourceProgress);
                    step.Set("frame", (double)frame.FrameIndex);
                    step.Set("progress", duration > 0 ? Math.Clamp(frame.TimeSeconds / duration, 0, 1) : 0d);
                    break;
                case "SpectrumBand":
                    MusicAnimation.SpectrumBand(step);
                    break;
                case "Beat":
                    MusicAnimation.Beat(step, frame.TimeSeconds);
                    break;
                case "Oscillator":
                    MusicAnimation.Oscillator(step, frame.TimeSeconds);
                    break;
                case "Pulse":
                    MusicAnimation.Pulse(step, frame.TimeSeconds);
                    break;
                case "LoadMaterial":
                    if (node.MaterialId is not { } materialId || materialId == Guid.Empty)
                    {
                        throw new InvalidDataException(LanguageCatalog.Get("GraphMaterialRequired"));
                    }
                    step.Set("material", new MaterialInstance(materialId));
                    break;
                case "SetMaterialFloat":
                case "SetMaterialVector":
                    step.Set("material", SetMaterialValue(step));
                    break;
                case "CombineColor":
                    step.Set("value", new PropertyValue(step.Number("r"), step.Number("g"), step.Number("b"), step.Number("a")));
                    break;
                case "CombineVector3":
                    step.Set("value", new PropertyValue(step.Number("x"), step.Number("y"), step.Number("z")));
                    break;
                case "SplitColor":
                case "SplitVector3":
                    var channels = step.Channels(node.Ports[0]);
                    var names = node.Kind == "SplitColor" ? "rgba" : "xyz";
                    for (var channel = 0; channel < names.Length; channel++)
                    {
                        step.Set(names[channel].ToString(), channels[channel]);
                    }
                    break;
                case "CombineVector2":
                    step.Set("value", new Vector2(step.Number("x"), step.Number("y")));
                    break;
                case "SplitVector2":
                    var vector = step.Vector("value");
                    step.Set("x", vector.X);
                    step.Set("y", vector.Y);
                    break;
                case "VectorRelay":
                    step.Set("value", step.Vector("value"));
                    break;
                case "Number":
                case "SetVariable":
                case "GetVariable":
                    var valuePort = node.Ports[0];
                    step.Set("value", valuePort.Type switch
                    {
                        "Vector2" => (object)step.Vector("value"),
                        "Vector3" or "Vector4" => step.Channels(valuePort),
                        _ => step.Number("value")
                    });
                    break;
                case "Map":
                    step.Set("value", step.Number("energy") * node.Gain);
                    break;
                case "Math":
                case "Compare":
                    step.Set("value", Calculate(step, NodeInputs.Operation(node)));
                    break;
                case "Remap":
                    step.Set("value", Remap(step));
                    break;
                case "Branch":
                case "LayerBranch":
                    var selected = step.Number("condition") != 0 ? "true" : "false";
                    if (edges.FirstOrDefault(edge => edge.Input == selected) is { } edge)
                    {
                        await Read(edge, scope).ConfigureAwait(false);
                    }
                    if (node.Kind == "Branch")
                    {
                        step.Set("value", step.Number(selected));
                    }
                    else
                    {
                        step.Set("layer", step.Input<TLayer?>(selected, null));
                    }
                    break;
                case "LoopInput":
                    step.Set("index", (double)scope.Index);
                    step.Set("accumulator", scope.Accumulator);
                    break;
                case "For":
                    var count = step.Number("count");
                    if (count < 0 || count >= long.MaxValue)
                    {
                        throw new InvalidDataException(LanguageCatalog.Get("GraphLoopCountRange"));
                    }
                    var value = step.Number("initial");
                    var body = edges.Where(e => e.Input is "next" or "item").ToArray();
                    var name = NodeInputs.Name(node);
                    var layers = new List<TLayer>();
                    for (long index = 0; index < (long)count; index++)
                    {
                        token.ThrowIfCancellationRequested();
                        var iteration = new FlowScope(scope, name, index, value);
                        foreach (var wire in body)
                        {
                            await Read(wire, iteration).ConfigureAwait(false);
                        }
                        if (step.Input<TLayer?>("item", null) is { } item)
                        {
                            layers.Add(item);
                        }
                        value = step.Number("next");
                    }
                    step.Set("value", value);
                    step.Set("layer", layers.Count > 0 ? compose?.Invoke(layers) : null);
                    break;
                case "Output":
                    if (!step.Connected("layer"))
                    {
                        throw new InvalidDataException(LanguageCatalog.Get("GraphConnectLayer"));
                    }
                    step.Set("layer", step.Input<TLayer?>("layer", null));
                    break;
                default:
                    if (evaluate is null)
                    {
                        throw new InvalidDataException(LanguageCatalog.Format("GraphUnknownNode", NodeLabels.Title(node)));
                    }
                    await evaluate(step).ConfigureAwait(false);
                    break;
            }
            scope.Values.Add(id, step);
            return step;
        }

        var result = await Visit(sink, new()).ConfigureAwait(false);
        return result.Outputs.GetValueOrDefault(output);
    }

    private static MaterialInstance SetMaterialValue(FlowStep step)
    {
        var source = step.Material();
        var key = step.Node.Settings.GetValueOrDefault("Property")?.Trim();
        if (string.IsNullOrEmpty(key))
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphMaterialPropertyRequired"));
        }

        // Several branches can share a material output. Parameter writes must leave other branches and earlier frames untouched.
        var next = source.Copy();
        if (step.Node.Kind == "SetMaterialFloat")
        {
            next.SetFloat(key, (float)step.Number("value"));
        }
        else
        {
            next.SetVector(key, step.Vector("value"));
        }
        if (next.Values[key].Any(v => !float.IsFinite(v)))
        {
            throw new InvalidDataException(LanguageCatalog.Format("GraphNonFiniteResult", NodeLabels.Title(step.Node)));
        }
        return next;
    }

    private static double Remap(FlowStep step)
    {
        var start = step.Number("inMin");
        var end = step.Number("inMax");
        if (start == end)
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphRemapRange"));
        }
        var t = (step.Number("value") - start) / (end - start);
        if (step.Number("clamp") != 0)
        {
            t = Math.Clamp(t, 0, 1);
        }
        var weight = NodeInputs.Operation(step.Node) switch
        {
            "Linear" => t,
            "SmoothStep" => t * t * (3 - 2 * t),
            "SmootherStep" => t * t * t * (t * (6 * t - 15) + 10),
            "EaseIn" => t * t,
            "EaseOut" => t * (2 - t),
            "EaseInOut" => t < .5 ? 2 * t * t : 1 - 2 * (1 - t) * (1 - t),
            _ => throw new InvalidDataException(LanguageCatalog.Get("GraphUnknownRemapCurve"))
        };
        return step.Number("outMin") * (1 - weight) + step.Number("outMax") * weight;
    }

    private static double Calculate(FlowStep step, string operation)
    {
        var a = step.Number("a");
        var b = step.Number("b");
        return operation switch
        {
            "Add" => a + b,
            "Subtract" => a - b,
            "Multiply" => a * b,
            "Divide" => a / b,
            "Modulo" => a % b,
            "Power" => Math.Pow(a, b),
            "Min" => Math.Min(a, b),
            "Max" => Math.Max(a, b),
            "Sin" => Math.Sin(a),
            "Cos" => Math.Cos(a),
            "Tan" => Math.Tan(a),
            "Abs" => Math.Abs(a),
            "Floor" => Math.Floor(a),
            "Ceiling" => Math.Ceiling(a),
            "Round" => Math.Round(a, MidpointRounding.AwayFromZero),
            "Sqrt" => Math.Sqrt(a),
            "Greater" => a > b ? 1 : 0,
            "GreaterOrEqual" => a >= b ? 1 : 0,
            "Less" => a < b ? 1 : 0,
            "LessOrEqual" => a <= b ? 1 : 0,
            "Equal" => a == b ? 1 : 0,
            "NotEqual" => a != b ? 1 : 0,
            _ => throw new InvalidDataException(LanguageCatalog.Format("GraphUnknownOperation", operation))
        };
    }
}
