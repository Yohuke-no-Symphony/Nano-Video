using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>当前节点在一次求值中的输入与输出，端口以稳定 ID 寻址。</summary>
public sealed class FlowStep
{
    internal FlowStep(VisualNode node)
    {
        Node = node;
    }

    public VisualNode Node { get; }
    internal Dictionary<string, object?> Inputs { get; } = [];
    internal Dictionary<string, object?> Outputs { get; } = [];

    public bool Connected(string port) => Inputs.ContainsKey(port);

    public T Input<T>(string port, T fallback) => Inputs.GetValueOrDefault(port) is T value ? value : fallback;

    public double Number(string port)
    {
        if (!Inputs.TryGetValue(port, out var value))
        {
            return NodeInputs.Value(Node, port);
        }
        return value is double number ? number :
            throw new InvalidDataException(LanguageCatalog.Format("GraphMissingNumericInput", NodeLabels.Title(Node), port));
    }

    public void Set(string port, object? value)
    {
        if (value is double number && !double.IsFinite(number))
        {
            throw new InvalidDataException(LanguageCatalog.Format("GraphNonFiniteResult", NodeLabels.Title(Node)));
        }
        Outputs[port] = value;
    }
}
