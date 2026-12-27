using VisualMusic.Core.Graph;

namespace VisualMusic.Graph;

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

    public double Number(string port) => Inputs.TryGetValue(port, out var value)
        ? value is double number ? number : throw new InvalidDataException($"「{Node.Label}」的 {port} 未收到数值。")
        : NodeInputs.Value(Node, port);

    public void Set(string port, object? value)
    {
        if (value is double number && !double.IsFinite(number))
        {
            throw new InvalidDataException($"「{Node.Label}」计算出了非有限数值，请检查输入。");
        }
        Outputs[port] = value;
    }
}
