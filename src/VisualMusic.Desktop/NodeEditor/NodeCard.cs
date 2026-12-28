using Avalonia;
using VisualMusic.Core.Graph;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.NodeEditor;

internal sealed record NodeCard(VisualNode[] Members, Rect Bounds, NodeSocket[] Sockets, string Title, bool Grouped)
{
    public const double WIDTH = 182;
    public const double HEADER = 30;
    private const double ROW = 25;
    public NodeField[] Fields { get; init; } = [];

    public IEnumerable<Guid> Ids => Members.Select(node => node.Id);

    public static NodeCard Create(VisualNode[] members, bool grouped, ILookup<Guid, Connection> inputs,
        ILookup<Guid, Connection> outputs)
    {
        var left = members.Min(node => node.X);
        var top = members.Min(node => node.Y);
        var ids = members.Select(node => node.Id).ToHashSet();
        var inputCount = 0;
        var outputCount = 0;
        List<NodeSocket> sockets = [];
        List<NodeField> fields = [];
        var head = members[0];
        var operations = NodeInputs.Operations(head.Kind);
        if (!grouped && (NodeInputs.HasName(head.Kind) || operations.Count > 0))
        {
            var rectangle = new Rect(left + 12, top + HEADER + 5, WIDTH - 24, 21);
            fields.Add(operations.Count == 0
                ? new(rectangle, "Name", "名称", NodeInputs.Name(head), false)
                : new(rectangle, "Operation", "运算", operations.GetValueOrDefault(NodeInputs.Operation(head), "请选择"), false));
        }
        var heading = HEADER + fields.Count * ROW;
        foreach (var node in members)
        {
            var ports = node.Ports.ToList();
            foreach (var input in inputs[node.Id].Select(edge => edge.Input).Distinct())
            {
                if (ports.All(port => port.IsOutput || port.Id != input))
                {
                    ports.Add(new(input, input, "Missing", false));
                }
            }
            foreach (var output in outputs[node.Id].Select(edge => edge.Output).Distinct())
            {
                if (ports.All(port => !port.IsOutput || port.Id != output))
                {
                    ports.Add(new(output, output, "Missing", true));
                }
            }
            foreach (var port in ports)
            {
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
                var x = left + (port.IsOutput ? WIDTH : 0);
                var center = top + heading + 16 + row * ROW;
                sockets.Add(new(node.Id, port, new(x, center)));
                if (!grouped && !port.IsOutput && port.Type == "Number" && !inputs[node.Id].Any(e => e.Input == port.Id))
                {
                    fields.Add(new(new(left + 68, center - 10, 56, 20), port.Id, port.Name,
                        NodeInputs.Text(node, port.Id), true, NodeInputs.UsesClock(node, port.Id) ? "时间" : null));
                }
            }
        }

        var height = heading + 10 + Math.Max(1, Math.Max(inputCount, outputCount)) * ROW;
        var title = grouped ? $"{members[0].GroupName ?? "节点组"} · {members.Length}" : members[0].Label;
        return new(members, new(left, top, WIDTH, height), sockets.ToArray(), title, grouped) { Fields = fields.ToArray() };
    }
}
