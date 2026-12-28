using NanoVideo.Core.Graph;

namespace NanoVideo.Graph;

public sealed record GraphInspection(
    IReadOnlyList<string> Errors,
    IReadOnlySet<Guid> InvalidNodes,
    IReadOnlySet<Connection> InvalidConnections,
    VisualNode[] OrderedNodes)
{
    internal Dictionary<(Guid Node, string Port, bool Output), NodePort> Ports { get; init; } = [];
    internal HashSet<(Guid Node, string Port, bool Output)> BlockedInputs { get; init; } = [];
    internal Connection[] Dependencies { get; init; } = [];

    /// <summary>返回从指定端口正向或反向连线时，能新建或替换连接且不会形成循环依赖的端口。</summary>
    public IReadOnlySet<(Guid Node, string Port, bool Output)> ConnectionTargets((Guid Node, string Port, bool Output) source)
    {
        HashSet<(Guid Node, string Port, bool Output)> targets = [];
        if (BlockedInputs.Contains(source) || !Ports.TryGetValue(source, out var origin))
        {
            return targets;
        }

        var neighbors = source.Output
            ? Dependencies.ToLookup(edge => edge.To, edge => edge.From)
            : Dependencies.ToLookup(edge => edge.From, edge => edge.To);
        HashSet<Guid> blocked = [source.Node];
        Stack<Guid> pending = new();
        pending.Push(source.Node);
        while (pending.TryPop(out var node))
        {
            foreach (var next in neighbors[node])
            {
                if (blocked.Add(next))
                {
                    pending.Push(next);
                }
            }
        }

        foreach (var (key, port) in Ports)
        {
            if (key.Output != source.Output && port.Type == origin.Type && !blocked.Contains(key.Node) && !BlockedInputs.Contains(key))
            {
                targets.Add(key);
            }
        }
        foreach (var edge in Dependencies)
        {
            if (source.Output && edge.From == source.Node && edge.Output == source.Port)
            {
                targets.Remove((edge.To, edge.Input, false));
            }
            else if (!source.Output && edge.To == source.Node && edge.Input == source.Port)
            {
                targets.Remove((edge.From, edge.Output, true));
            }
        }
        return targets;
    }
}
