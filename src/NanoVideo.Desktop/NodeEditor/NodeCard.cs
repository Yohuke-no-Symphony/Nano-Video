using Avalonia;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed record NodeCard(VisualNode[] Members, Rect Bounds, NodeSocket[] Sockets, string Title, bool Grouped)
{
    public const double WIDTH = 182;
    public const double HEADER = 30;
    private const double ROW = 25;
    public NodeField[] Fields { get; init; } = [];

    public IEnumerable<Guid> Ids => Members.Select(node => node.Id);

    public static NodeCard Create(VisualNode[] members, bool grouped, ILookup<Guid, Connection> inputs,
        ILookup<Guid, Connection> outputs, IReadOnlySet<(Guid Node, string Port, bool Output)>? expandedPorts)
    {
        var left = members.Min(node => node.X);
        var top = members.Min(node => node.Y);
        var ids = members.Select(node => node.Id).ToHashSet();
        var inputCount = 0;
        var outputCount = 0;
        List<NodeSocket> sockets = [];
        List<NodeField> fields = [];
        var head = members[0];
        var hasVectors = members.Any(n => n.Ports.Any(p => p.Type == "Vector2"));
        var hasTime = members.Any(n => n.Ports.Any(p => NodeInputs.IsTime(n, p)));
        var width = hasTime ? 244 : hasVectors ? 216 : WIDTH;
        var operations = NodeInputs.Operations(head.Kind);
        if (!grouped && (NodeInputs.HasName(head.Kind) || operations.Count > 0))
        {
            var rectangle = new Rect(left + 12, top + HEADER + 5, width - 24, 21);
            var key = NodeInputs.Operation(head);
            fields.Add(operations.Count == 0
                ? new(rectangle, "Name", UiLanguage.Get("SequenceName"), NodeLabels.Variable(head), false)
                : new(rectangle, "Operation", UiLanguage.Get("NodeOperation"),
                    UiLanguage.Get(operations.ContainsKey(key) ? NodeLabels.OperationId(head.Kind, key) : "NodeChoose"), false));
        }
        var heading = HEADER + fields.Count * ROW;
        foreach (var node in members)
        {
            var wired = inputs[node.Id].Select(edge => edge.Input).ToHashSet();
            var sent = outputs[node.Id].Select(edge => edge.Output).ToHashSet();
            List<NodePort> ports = [];
            var opened = new HashSet<(string Id, bool Output)>();
            var components = new Dictionary<(string Id, bool Output), string>();
            foreach (var port in node.Ports)
            {
                ports.Add(port);
                if (port.Type != "Vector2")
                {
                    continue;
                }
                var axes = NodeInputs.Components(node, port);
                if (expandedPorts?.Contains((node.Id, port.Id, port.IsOutput)) == true ||
                    axes.Any(axis => (port.IsOutput ? sent : wired).Contains(axis.Id)))
                {
                    opened.Add((port.Id, port.IsOutput));
                    foreach (var axis in axes)
                    {
                        components[(axis.Id, axis.IsOutput)] = port.Id;
                        ports.Add(axis);
                    }
                }
            }
            foreach (var input in wired)
            {
                if (ports.All(port => port.IsOutput || port.Id != input))
                {
                    ports.Add(new(input, input, "Missing", false));
                }
            }
            foreach (var output in sent)
            {
                if (ports.All(port => !port.IsOutput || port.Id != output))
                {
                    ports.Add(new(output, output, "Missing", true));
                }
            }
            var compactRows = new HashSet<int>();
            var outputRows = ports.Count(port => port.IsOutput);
            foreach (var port in ports.OrderBy(p => p.IsOutput))
            {
                if (port.IsOutput && !grouped && hasVectors)
                {
                    while (compactRows.Contains(outputCount))
                    {
                        outputCount++;
                    }
                }
                if (grouped)
                {
                    var neighbors = port.IsOutput
                        ? outputs[node.Id].Where(edge => edge.Output == port.Id).Select(edge => edge.To)
                        : inputs[node.Id].Where(edge => edge.Input == port.Id).Select(edge => edge.From);
                    var connected = neighbors.ToArray();
                    if (connected.Length > 0 && connected.All(ids.Contains))
                    {
                        continue;
                    }
                }

                var row = port.IsOutput ? outputCount++ : inputCount++;
                var x = left + (port.IsOutput ? width : 0);
                var center = top + heading + 16 + row * ROW;
                var label = NodeLabels.Port(node, port);
                var expanded = opened.Contains((port.Id, port.IsOutput));
                var parent = components.GetValueOrDefault((port.Id, port.IsOutput));
                sockets.Add(new(node.Id, port, new(x, center), label)
                {
                    Expanded = expanded, Component = parent is not null
                });
                if (grouped || port.IsOutput || wired.Contains(port.Id) || parent is not null && wired.Contains(parent))
                {
                    continue;
                }
                if (port.Type == "Number")
                {
                    var sharesRow = row - compactRows.Count < outputRows;
                    var time = NodeInputs.IsTime(node, port);
                    var fieldWidth = time ? 110 : !sharesRow && hasVectors ? width - 108 : 56;
                    var fieldLeft = sharesRow ? left + 68 : hasVectors ? left + 100 : left + width - 12 - fieldWidth;
                    fields.Add(new(new(fieldLeft, center - 10, fieldWidth, 20), port.Id, label,
                        NodeInputs.Text(node, port.Id), true, NodeInputs.UsesClock(node, port.Id) ? UiLanguage.Get("NodeTime") : null)
                    {
                        IsTime = time,
                        LabelBounds = new(left + 12, center - 10, fieldLeft - left - 12, 20)
                    });
                }
                else if (port.Type == "Vector2" && !expanded)
                {
                    compactRows.Add(row);
                    var axes = NodeInputs.Components(node, port);
                    for (var index = 0; index < axes.Length; index++)
                    {
                        var axis = axes[index];
                        var start = left + 84 + index * 62;
                        fields.Add(new(new(start + 16, center - 10, 46, 20), axis.Id, axis.Name,
                            NodeInputs.Text(node, axis.Id), true)
                        {
                            LabelBounds = new(start, center - 10, 16, 20), CompactPort = port.Id
                        });
                    }
                }
            }
        }

        var height = heading + 10 + Math.Max(1, Math.Max(inputCount, outputCount)) * ROW;
        var title = grouped ? $"{head.GroupName ?? UiLanguage.Get("NodeGroup")} · {members.Length}" : NodeLabels.Title(head);
        return new(members, new(left, top, width, height), sockets.ToArray(), title, grouped) { Fields = fields.ToArray() };
    }
}
