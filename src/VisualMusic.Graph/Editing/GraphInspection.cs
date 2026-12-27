using VisualMusic.Core.Graph;

namespace VisualMusic.Graph;

public sealed record GraphInspection(
    IReadOnlyList<string> Errors,
    IReadOnlySet<Guid> InvalidNodes,
    IReadOnlySet<Connection> InvalidConnections,
    VisualNode[] OrderedNodes);
