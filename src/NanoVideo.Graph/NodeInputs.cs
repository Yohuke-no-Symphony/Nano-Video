using System.Globalization;
using NanoVideo.Core.Graph;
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

    /// <summary>指定未接线且未填写数值时使用当前动画时间的端口。</summary>
    public static bool UsesClock(VisualNode node, string portId) =>
        (node.Kind, portId) is ("Beat" or "Oscillator", "seconds") or ("Pulse", "phase");

    public static VisualNode WithValue(VisualNode node, string portId, string text)
    {
        if (!Numbers(node).Any(port => port.Id == portId))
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
        ("Subgraph", _) => Numbers(node).FirstOrDefault(port => port.Id == id)?.DefaultValue ?? 0,
        ("SpectrumBand", "end") or ("Pulse", "width") => .25,
        ("Beat", "bpm") => 120,
        ("Oscillator", "frequency") => 1,
        _ => Default(id)
    };

    private static double Default(string portId) => portId switch
    {
        "arc" => 83,
        "energy" or "opacity" or "motion" or "count" or "scaleX" or "scaleY" or "inMax" or "outMax" or "clamp" => 1,
        _ => 0
    };

    private static double Parse(VisualNode node, string portId, string value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? number : throw new InvalidDataException(
                LanguageCatalog.Format("NodeFiniteValueRequired", NodeLabels.Title(node), portId));
}
