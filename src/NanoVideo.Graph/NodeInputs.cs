using System.Globalization;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class NodeInputs
{
    private static readonly IReadOnlyDictionary<string, string> math = Options("Math",
        "Add", "Subtract", "Multiply", "Divide", "Modulo", "Power", "Min", "Max",
        "Sin", "Cos", "Tan", "Abs", "Floor", "Ceiling", "Round", "Sqrt");

    private static readonly IReadOnlyDictionary<string, string> comparisons = Options("Compare",
        "Greater", "GreaterOrEqual", "Less", "LessOrEqual", "Equal", "NotEqual");

    private static readonly IReadOnlyDictionary<string, string> curves = Options("Remap",
        "Linear", "SmoothStep", "SmootherStep", "EaseIn", "EaseOut", "EaseInOut");

    private static IReadOnlyDictionary<string, string> Options(string kind, params string[] keys) =>
        keys.ToDictionary(key => key, key => LanguageCatalog.DefaultText(NodeLabels.OperationId(kind, key)));

    public static IEnumerable<NodePort> Numbers(VisualNode node) =>
        node.Ports.Where(port => !port.IsOutput && port.Type == "Number");

    public static IEnumerable<NodePort> Vectors(VisualNode node) =>
        node.Ports.Where(port => !port.IsOutput && port.Type == "Vector2");

    public static NodePort[] Components(VisualNode node, NodePort vector)
    {
        if (vector.Type != "Vector2")
        {
            return [];
        }
        var (x, y) = VectorPorts.Components(node.Kind, vector.Id);
        return
        [
            new(x, "X", "Number", vector.IsOutput) { DefaultValue = vector.VectorDefaultValue?.X },
            new(y, "Y", "Number", vector.IsOutput) { DefaultValue = vector.VectorDefaultValue?.Y }
        ];
    }

    public static IEnumerable<NodePort> Endpoints(VisualNode node)
    {
        foreach (var port in node.Ports)
        {
            yield return port;
            foreach (var axis in Components(node, port))
            {
                yield return axis;
            }
        }
    }

    public static VisualNode WithVariableType(VisualNode node, string type)
    {
        if (node.Kind is not ("GetVariable" or "SetVariable") || !LogicGraphs.Types.Contains(type))
        {
            throw new ArgumentException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        if (node.Ports.All(port => port.Type == type))
        {
            return node;
        }
        var settings = new Dictionary<string, string>(node.Settings);
        settings.Remove("value");
        settings.Remove("value.X");
        settings.Remove("value.Y");
        return node with
        {
            Settings = settings,
            Ports = node.Ports.Select(port => port with
            {
                Type = type,
                ExtendedDefaultValue = !port.IsOutput && type is "Vector3" or "Vector4"
                    ? new PropertyValue(0, 0, 0, 0, LogicGraphs.Width(type)) : null
            }).ToArray()
        };
    }

    public static Vector2 Vector(VisualNode node, string portId, Vector2 fallback = default)
    {
        foreach (var port in node.Ports)
        {
            if (!port.IsOutput && port.Id == portId && port.VectorDefaultValue is { } initial)
            {
                fallback = initial;
                break;
            }
        }
        var (x, y) = VectorPorts.Components(node.Kind, portId);
        return new(node.Settings.TryGetValue(x, out var a) ? Parse(node, x, a) : fallback.X,
            node.Settings.TryGetValue(y, out var b) ? Parse(node, y, b) : fallback.Y);
    }

    public static bool SupportsChannels(VisualNode node, NodePort port) =>
        !port.IsOutput && (port.Type is "Vector3" or "Vector4" && node.Kind is "Shader" or "Subgraph" or "SetVariable" ||
            port.Type == "Vector3" && node.Kind is "Code" or "Draw" or "SplitVector3");

    public static PropertyValue Channels(VisualNode node, NodePort port)
    {
        var width = LogicGraphs.Width(port.Type);
        if (!port.IsOutput && width is 3 or 4)
        {
            if (node.Settings.TryGetValue(port.Id, out var text))
            {
                if (GraphInputDefaults.TryParse(text, width, out var value))
                {
                    return value;
                }
            }
            else if (port.ExtendedDefaultValue is { IsValid: true } initial && initial.Count == width)
            {
                return initial;
            }
        }
        throw new InvalidDataException(LanguageCatalog.Format("NodeFiniteValueRequired", NodeLabels.Title(node), port.Id));
    }

    public static VisualNode WithChannels(VisualNode node, string portId, string text)
    {
        var port = node.Ports.SingleOrDefault(p => !p.IsOutput && p.Id == portId && p.Type is "Vector3" or "Vector4")
            ?? throw new InvalidDataException(LanguageCatalog.Get("NodeNumericPortRequired"));
        var settings = new Dictionary<string, string>(node.Settings);
        if (string.IsNullOrWhiteSpace(text))
        {
            settings.Remove(portId);
        }
        else if (GraphInputDefaults.TryParse(text, LogicGraphs.Width(port.Type), out var value) &&
            !Enumerable.Range(0, value.Count).Any(i => value[i] < port.Minimum || value[i] > port.Maximum))
        {
            settings[portId] = GraphInputDefaults.Format(value);
        }
        else
        {
            throw new InvalidDataException(LanguageCatalog.Format("NodeFiniteValueRequired", NodeLabels.Title(node), portId));
        }
        return node with { Settings = settings };
    }

    public static VisualNode WithVector(VisualNode node, string portId, Vector2 value)
    {
        var (x, y) = VectorPorts.Components(node.Kind, portId);
        var next = WithValue(node, x, value.X.ToString("R", CultureInfo.InvariantCulture));
        return WithValue(next, y, value.Y.ToString("R", CultureInfo.InvariantCulture));
    }

    public static IReadOnlyDictionary<string, string> Operations(string kind) => kind switch
    {
        "Math" => math,
        "Compare" => comparisons,
        "Remap" => curves,
        _ => System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty
    };

    public static string Operation(VisualNode node) => node.Kind switch
    {
        "Math" => node.Settings.GetValueOrDefault("Operation", "Add"),
        "Compare" => node.Settings.GetValueOrDefault("Operation", "Greater"),
        "Remap" => node.Settings.GetValueOrDefault("Operation", "Linear"),
        _ => ""
    };

    public static bool HasName(string kind) => kind is "SetVariable" or "GetVariable" or "LoopInput" or "For";

    public static string Name(VisualNode node)
    {
        if (!HasName(node.Kind))
        {
            return "";
        }
        return NodeLabels.VariableId(node) is { } id ? LanguageCatalog.DefaultText(id) : node.Settings["Name"].Trim();
    }

    public static string Text(VisualNode node, string portId) => node.Settings.TryGetValue(portId, out var text)
        ? text : node.Kind is "Code" or "Draw" || portId is "pivotX" or "pivotY" || UsesClock(node, portId)
            ? "" : Default(node, portId).ToString(CultureInfo.InvariantCulture);

    /// <summary>Identifies ports that use current animation time in the absence of a wire or explicit value.</summary>
    public static bool UsesClock(VisualNode node, string portId) =>
        (node.Kind, portId) is ("Beat" or "Oscillator", "seconds") or ("Pulse", "phase");

    /// <summary>Includes built-in seconds inputs in graphs saved before time widgets were available.</summary>
    public static bool IsTime(VisualNode node, NodePort port) =>
        !port.IsOutput && port.Type == "Number" && (port.Widget == "time" ||
            (node.Kind, port.Id) is ("Beat", "seconds" or "offset") or ("Oscillator", "seconds")
                or ("VfxInitialize", "life" or "lifeSpread") or ("VfxTrail", "duration"));

    public static double DragStep(VisualNode node, string portId) => (node.Kind, portId) switch
    {
        ("Transform", "x" or "y" or "pivotX" or "pivotY" or "angle") => 1,
        ("Transform", "opacity") or ("SpectrumBand", "start" or "end") or ("Pulse", "attack" or "width") => .005,
        ("For", "count") or ("Beat" or "OnBeat", "bpm") => 1,
        (_, "arc") when MusicVisual.Catalog.TryGet(node.Kind, out var visual) && visual.Scroll => 1,
        _ => .01
    };

    public static double ClampDrag(VisualNode node, string portId, double value)
    {
        if (node.Kind is "Code" or "Draw")
        {
            foreach (var port in node.Ports)
            {
                if (!port.IsOutput && port.Minimum is { } min && port.Maximum is { } max && min <= max &&
                    (port.Id == portId || port.Type == "Vector2" && (port.Id + ".X" == portId || port.Id + ".Y" == portId)))
                {
                    return Math.Clamp(value, min, max);
                }
            }
        }
        return (node.Kind, portId) switch
        {
            ("Transform", "opacity") or ("SpectrumBand", "start" or "end") or ("Pulse", "attack" or "width")
                => Math.Clamp(value, 0, 1),
            ("For", "count") => Math.Max(0, value),
            _ => value
        };
    }

    public static VisualNode WithValue(VisualNode node, string portId, string text)
    {
        if (!Endpoints(node).Any(port => !port.IsOutput && port.Type == "Number" && port.Id == portId))
        {
            throw new InvalidDataException(LanguageCatalog.Get("NodeNumericPortRequired"));
        }
        var settings = new Dictionary<string, string>(node.Settings);
        if (string.IsNullOrWhiteSpace(text))
        {
            settings.Remove(portId);
        }
        else
        {
            settings[portId] = Parse(node, portId, text).ToString("R", CultureInfo.InvariantCulture);
        }
        return node with { Settings = settings };
    }

    public static double Value(VisualNode node, string portId) =>
        node.Settings.TryGetValue(portId, out var text) ? Parse(node, portId, text) : Default(node, portId);

    private static double Default(VisualNode node, string id) => (node.Kind, id) switch
    {
        ("Shader", _) when node.Ports.FirstOrDefault(port => !port.IsOutput && port.Id == id)?.DefaultValue is { } number => number,
        _ when node.Kind.StartsWith("Shader", StringComparison.Ordinal) && node.Kind != "Shader" =>
            Endpoints(node).FirstOrDefault(port => !port.IsOutput && port.Id == id)?.DefaultValue ?? 0,
        _ when node.Kind.StartsWith("Vfx", StringComparison.Ordinal) => Endpoints(node).FirstOrDefault(port => !port.IsOutput && port.Id == id)?.DefaultValue ?? 0,
        ("Subgraph" or "CombineColor" or "TextCue" or "TextCueMap" or "TextCueProgress" or "TextCueEvent" or "TextCueRange", _)
            => Endpoints(node).FirstOrDefault(port => !port.IsOutput && port.Id == id)?.DefaultValue ?? 0,
        ("SpectrumBand", "end") or ("Pulse", "width") => .25,
        (_, "arc") when MusicVisual.Catalog.TryGet(node.Kind, out var visual) && visual.Arc => 83,
        ("Beat" or "OnBeat", "bpm") => 120,
        ("Oscillator", "frequency") => 1,
        _ => Default(id)
    };

    private static double Default(string portId) => portId switch
    {
        "energy" or "opacity" or "motion" or "count" or "scaleX" or "scaleY" or "inMax" or "outMax" or "clamp" => 1,
        _ => 0
    };

    private static double Parse(VisualNode node, string portId, string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? number : throw new InvalidDataException(
                LanguageCatalog.Format("NodeFiniteValueRequired", NodeLabels.Title(node), portId));
}
