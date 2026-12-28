using NanoVideo.Core.Graph;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed class ConnectionDrag(NodeSocket source, GraphInspection inspection)
{
    private readonly IReadOnlySet<(Guid Node, string Port, bool Output)> targets = inspection.ConnectionTargets(source.Key);

    public NodeSocket Source { get; } = source;

    public bool IsActive((Guid Node, string Port, bool Output) key) => key == Source.Key || targets.Contains(key);

    public Connection? ConnectTo(NodeSocket? target)
    {
        if (target is null || !targets.Contains(target.Key))
        {
            return null;
        }

        var output = Source.Port.IsOutput ? Source : target;
        var input = Source.Port.IsOutput ? target : Source;
        return new(output.NodeId, output.Port.Id, input.NodeId, input.Port.Id);
    }
}
