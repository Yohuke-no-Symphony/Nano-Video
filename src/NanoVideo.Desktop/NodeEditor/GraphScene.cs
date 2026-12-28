using Avalonia;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed class GraphScene
{
    private readonly Dictionary<(Guid Id, string Port, bool Output), NodeSocket> ports = [];

    public GraphScene(NodeGraph graph, IReadOnlySet<(Guid Node, string Port, bool Output)>? expandedPorts = null)
    {
        var inputs = graph.Connections.ToLookup(edge => edge.To);
        var outputs = graph.Connections.ToLookup(edge => edge.From);
        var groups = graph.Nodes.Where(node => node.GroupId.HasValue && node.Collapsed)
            .ToLookup(node => node.GroupId!.Value);
        HashSet<Guid> seen = [];
        List<NodeCard> cards = [];
        foreach (var node in graph.Nodes)
        {
            var grouped = node.GroupId.HasValue && node.Collapsed;
            if (grouped && !seen.Add(node.GroupId!.Value))
            {
                continue;
            }

            var card = NodeCard.Create(grouped ? groups[node.GroupId!.Value].ToArray() : [node], grouped, inputs, outputs, expandedPorts);
            cards.Add(card);
            foreach (var socket in card.Sockets)
            {
                ports[socket.Key] = socket;
            }
        }
        Cards = cards.ToArray();
        Bounds = Cards.Length == 0 ? default : Cards.Select(card => card.Bounds).Aggregate((a, b) => a.Union(b));
        Expanded = Cards.Where(card => !card.Grouped && card.Members[0].GroupId.HasValue)
            .GroupBy(card => card.Members[0].GroupId!.Value).Select(group => group.ToArray()).ToArray();
        foreach (var group in Expanded)
        {
            Bounds = Bounds.Union(GroupBounds(group.Select(card => card.Bounds)));
        }
    }

    public static Rect GroupBounds(IEnumerable<Rect> rectangles) =>
        rectangles.Aggregate((first, next) => first.Union(next)).Inflate(new Thickness(14, 36, 14, 14));

    public NodeCard[] Cards { get; }
    public string LanguageId { get; } = UiLanguage.Current;
    public NodeCard[][] Expanded { get; }
    public Rect Bounds { get; }

    public NodeSocket? Socket(Guid id, string port, bool output)
    {
        return ports.GetValueOrDefault((id, port, output));
    }

    public NodeSocket? SocketAt(Point position, double radius)
    {
        return ports.Values.FirstOrDefault(socket => Math.Abs(position.X - socket.Position.X) <= radius &&
            Math.Abs(position.Y - socket.Position.Y) <= radius);
    }
}
