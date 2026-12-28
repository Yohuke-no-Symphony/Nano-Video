using Avalonia;
using NanoVideo.Core.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed record NodeSocket(Guid NodeId, NodePort Port, Point Position, string Label)
{
    public bool Expanded { get; init; }
    public bool Component { get; init; }
    public Rect Toggle => Port.Type == "Vector2"
        ? new(Position.X + (Port.IsOutput ? -29 : 11), Position.Y - 10, 18, 20) : default;

    public (Guid Node, string Port, bool Output) Key => (NodeId, Port.Id, Port.IsOutput);
}
