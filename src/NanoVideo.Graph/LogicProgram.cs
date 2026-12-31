using NanoVideo.Core.Frames;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public sealed class LogicProgram
{
    private readonly Dictionary<string, FlowProgram<object>> programs;

    internal LogicProgram(NodeGraph graph, NodePort[] outputs)
    {
        Outputs = outputs;
        Nodes = graph.Nodes;
        programs = outputs.ToDictionary(port => port.Id, port => new FlowProgram<object>(graph, Guid.ParseExact(port.Id, "N")));
    }

    public IReadOnlyList<NodePort> Outputs { get; }
    public IReadOnlyList<VisualNode> Nodes { get; }

    public PropertyValue Evaluate(string output, FrameContext frame, VideoTime duration,
        Func<VisualNode, PropertyValue> input, Func<VisualNode, double[]?> events,
        CancellationToken token = default, double? eventWindow = null)
    {
        if (!programs.TryGetValue(output, out var program))
        {
            throw new InvalidDataException(LanguageCatalog.Format("DriverMissing", output));
        }
        // All nodes run on the evaluation thread. Property frame recursion checks require synchronous input callbacks.
        var result = program.EvaluateAsync(frame, duration, "value", Visit, token: token, yieldLoops: false)
            .GetAwaiter().GetResult();
        return result switch
        {
            double number => number,
            Vector2 vector => vector,
            PropertyValue channels when channels.IsValid => channels,
            _ => throw new InvalidDataException(LanguageCatalog.Format("DriverInvalid", output))
        };

        ValueTask Visit(FlowStep step)
        {
            var node = step.Node;
            switch (node.Kind)
            {
                case "EffectInput":
                    var value = input(node);
                    if (value.Count != LogicGraphs.Width(node.Ports[0].Type))
                    {
                        throw new InvalidDataException(LanguageCatalog.Format("DriverInvalid", node.Label));
                    }
                    step.Set("value", value.Count switch
                    {
                        1 => (object)value.Scalar,
                        2 => value.Vector,
                        _ => value
                    });
                    break;
                case "LogicOutput":
                    if (node.Ports[0].Type is "Vector3" or "Vector4")
                    {
                        step.Set("value", step.Channels(node.Ports[0]));
                    }
                    else if (node.Ports[0].Type == "Vector2")
                    {
                        step.Set("value", step.Vector("value"));
                    }
                    else
                    {
                        step.Set("value", step.Number("value"));
                    }
                    break;
                case "OnClipEnter":
                case "OnBeat":
                case "OnMarker":
                    ReadEvents(step, frame, events(node), eventWindow);
                    break;
                case "SetProperty":
                    step.Set("value", step.Number("trigger") > 0 ? step.Number("value") : step.Number("fallback"));
                    break;
                case "Emit":
                    step.Set("value", Math.Max(0, Math.Floor(step.Number("trigger"))) * Math.Max(0, Math.Floor(step.Number("count"))));
                    break;
                default:
                    throw new InvalidDataException(LanguageCatalog.Format("GraphNodeNotSupported", node.Kind));
            }
            return ValueTask.CompletedTask;
        }
    }

    // Use half-open time windows so seeks, reverse playback and repeated sampling neither consume nor double-count events.
    private static void ReadEvents(FlowStep step, FrameContext frame, double[]? events, double? eventWindow)
    {
        var dt = eventWindow ?? (double)frame.FrameRate.Denominator / frame.FrameRate.Numerator;
        var local = frame.ClipSeconds;
        if (step.Node.Kind == "OnClipEnter")
        {
            var entering = dt == 0 ? Math.Abs(local) < 1e-10 : local >= 0 && local < dt - 1e-10;
            step.Set("value", entering ? 1d : 0d);
            step.Set("elapsed", local);
            return;
        }
        double index;
        double count;
        double elapsed;
        if (events is not null)
        {
            var time = frame.SourceSeconds;
            var previous = UpperBound(events, time - dt, dt > 0);
            var current = UpperBound(events, time);
            index = current - 1;
            count = current - previous;
            elapsed = current > 0 ? Math.Max(0, time - events[current - 1]) : 0;
        }
        else
        {
            var bpm = step.Number("bpm");
            if (bpm <= 0)
            {
                throw new InvalidDataException(LanguageCatalog.Format("DriverInvalid", step.Node.Label));
            }
            var scale = bpm / 60;
            index = Math.Floor(local * scale + 1e-9);
            count = dt == 0 ? (Math.Abs(local * scale - index) < 1e-9 ? 1 : 0)
                : index - Math.Floor((local - dt) * scale + 1e-9);
            elapsed = Math.Max(0, local - index / scale);
        }
        step.Set("value", count);
        step.Set("index", index);
        step.Set("elapsed", elapsed);
    }

    private static int UpperBound(double[] items, double time, bool inclusive = true)
    {
        var left = 0;
        var right = items.Length;
        while (left < right)
        {
            var middle = left + (right - left) / 2;
            if (inclusive ? items[middle] <= time + 1e-10 : items[middle] < time - 1e-10)
            {
                left = middle + 1;
            }
            else
            {
                right = middle;
            }
        }
        return left;
    }
}
