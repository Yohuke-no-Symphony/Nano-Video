using NanoVideo.Core.Graph;

namespace NanoVideo.Graph;

public sealed record GraphInspection(
    IReadOnlyList<string> Errors,
    IReadOnlySet<Guid> InvalidNodes,
    IReadOnlySet<Connection> InvalidConnections,
    VisualNode[] OrderedNodes);
