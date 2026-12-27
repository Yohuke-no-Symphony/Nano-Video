namespace VisualMusic.Graph;

internal sealed class FlowScope(FlowScope? parent = null, string name = "", long index = 0, double accumulator = 0)
{
    internal FlowScope? Parent { get; } = parent;
    internal string Name { get; } = name;
    internal long Index { get; } = index;
    internal double Accumulator { get; } = accumulator;
    internal Dictionary<Guid, FlowStep> Values { get; } = [];
}
