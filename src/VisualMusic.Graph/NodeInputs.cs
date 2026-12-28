using System.Globalization;
using VisualMusic.Core.Graph;

namespace VisualMusic.Graph;

public static class NodeInputs
{
    private static readonly IReadOnlyDictionary<string, string> math = new Dictionary<string, string>
    {
        ["Add"] = "相加 +", ["Subtract"] = "相减 −", ["Multiply"] = "相乘 ×", ["Divide"] = "相除 ÷",
        ["Modulo"] = "取余 %", ["Power"] = "乘方", ["Min"] = "最小值", ["Max"] = "最大值",
        ["Sin"] = "正弦（弧度）", ["Cos"] = "余弦（弧度）", ["Tan"] = "正切（弧度）",
        ["Abs"] = "绝对值", ["Floor"] = "向下取整", ["Ceiling"] = "向上取整", ["Round"] = "四舍五入",
        ["Sqrt"] = "平方根"
    };
    private static readonly IReadOnlyDictionary<string, string> comparisons = new Dictionary<string, string>
    {
        ["Greater"] = "大于 >", ["GreaterOrEqual"] = "大于等于 ≥", ["Less"] = "小于 <",
        ["LessOrEqual"] = "小于等于 ≤", ["Equal"] = "等于 =", ["NotEqual"] = "不等于 ≠"
    };
    private static readonly IReadOnlyDictionary<string, string> curves = new Dictionary<string, string>
    {
        ["Linear"] = "线性", ["SmoothStep"] = "三次平滑", ["SmootherStep"] = "五次平滑",
        ["EaseIn"] = "缓入", ["EaseOut"] = "缓出", ["EaseInOut"] = "缓入缓出"
    };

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
        return node.Settings.TryGetValue("Name", out var text) && !string.IsNullOrWhiteSpace(text)
            ? text.Trim() : node.Kind is "LoopInput" or "For" ? "循环" : "变量";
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
            throw new InvalidDataException("请指定数值输入端口。");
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
            ? number : throw new InvalidDataException($"「{node.Label}」的 {portId} 需要有限数值。");
}
