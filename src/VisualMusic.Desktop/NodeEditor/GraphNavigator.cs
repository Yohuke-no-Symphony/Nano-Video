using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using VisualMusic.Core.Graph;
using VisualMusic.Desktop.Workbench;

namespace VisualMusic.Desktop.NodeEditor;

internal sealed class GraphNavigator : UserControl
{
    private readonly StackPanel trail = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly Button menu = new() { Name = "GraphTreeButton", Content = "☰", Classes = { "flat" } };
    private readonly Button up;
    private readonly Button timeline;
    private GraphAsset root = new(Guid.Empty, "", new([], []));
    private GraphAsset[] graphs = [];
    private Guid[] path = [];

    public GraphNavigator()
    {
        IsVisible = false;
        ToolTip.SetTip(menu, "当前主图与全部子图引用");
        menu.Click += (_, _) => ShowTree();
        up = WorkbenchIcon.Button("Undo", "返回上一级图", () => Navigate?.Invoke(path[..^1]));
        up.Name = "GraphUp";
        timeline = WorkbenchIcon.Button("Timeline", "返回当前时间轴主图", () => Main?.Invoke());
        timeline.Name = "GraphMain";
        var strip = new ScrollViewer
        {
            Content = trail,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetColumn(strip, 1);
        Content = new Grid
        {
            ColumnDefinitions = new("Auto,*"), Background = Brush.Parse("#1B1D20"),
            Children =
            {
                new StackPanel { Margin = new(5, 0), Orientation = Orientation.Horizontal, Children = { menu, timeline, up } },
                strip
            }
        };
    }

    public event Action<Guid[]>? Navigate;
    public event Action? Main;
    internal Flyout? Tree { get; private set; }

    public void Update(GraphAsset origin, GraphAsset[] definitions, bool standalone, Guid[] current)
    {
        root = origin;
        graphs = definitions;
        path = current;
        IsVisible = standalone || graphs.Length > 0;
        timeline.IsVisible = standalone;
        up.IsVisible = path.Length > 0;
        trail.Children.Clear();
        if (!IsVisible)
        {
            return;
        }
        trail.Children.Add(Link(root.Name, []));
        var graph = root.Graph;
        for (var i = 0; i < path.Length; i++)
        {
            var item = graph.Nodes.First(node => node.Id == path[i]);
            trail.Children.Add(WorkbenchIcon.Create("ChevronRight", 12));
            trail.Children.Add(Link(Title(graph, item), path[..(i + 1)]));
            graph = graphs.First(asset => asset.Id == item.GraphId).Graph;
        }
    }

    private static string Title(NodeGraph graph, VisualNode item)
    {
        var same = graph.Nodes.Where(node => node.Kind == "Subgraph" && node.Label == item.Label).ToList();
        return same.Count > 1 ? $"{item.Label} · {same.IndexOf(item) + 1}" : item.Label;
    }

    private Button Link(string text, Guid[] target)
    {
        var button = new Button { Content = text, Tag = target, Classes = { "flat" }, FontSize = 12 };
        if (path.SequenceEqual(target))
        {
            button.Foreground = Brush.Parse("#73D8C1");
            button.Background = Brush.Parse("#2A403C");
        }
        button.Click += (_, _) =>
        {
            Tree?.Hide();
            Navigate?.Invoke(target);
        };
        return button;
    }

    private void ShowTree()
    {
        var panel = new ScrollViewer
        {
            MaxHeight = 380, MinWidth = 228, MaxWidth = 490, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = Branch(root, root.Name, [], [])
        };
        Tree = new() { Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft };
        Tree.ShowAt(menu);
    }

    private Control Branch(GraphAsset asset, string text, Guid[] target, HashSet<Guid> ancestors)
    {
        var link = Link(text, target);
        var children = asset.Graph.Nodes.Where(n => n.Kind == "Subgraph").ToArray();
        if (children.Length == 0)
        {
            link.Margin = new(28, 0, 0, 0);
            return link;
        }

        var descendants = new StackPanel { Margin = new(18, 0, 0, 0), IsVisible = false };
        var expand = new Button { Content = "▸", Classes = { "flat" }, Width = 28 };
        void Toggle()
        {
            if (descendants.Children.Count == 0)
            {
                var seen = new HashSet<Guid>(ancestors) { asset.Id };
                foreach (var child in children)
                {
                    var definition = graphs.FirstOrDefault(item => item.Id == child.GraphId);
                    var title = Title(asset.Graph, child);
                    if (definition is null || seen.Contains(definition.Id))
                    {
                        descendants.Children.Add(new TextBlock
                        {
                            Text = $"{title} · {(definition is null ? "文件缺失" : "循环引用")}",
                            Foreground = Brush.Parse("#FF9993"), Margin = new(28, 5)
                        });
                        continue;
                    }
                    descendants.Children.Add(Branch(definition, title, [.. target, child.Id], seen));
                }
            }
            descendants.IsVisible = !descendants.IsVisible;
            expand.Content = descendants.IsVisible ? "▾" : "▸";
        }
        expand.Click += (_, _) => Toggle();
        if (path.AsSpan().StartsWith(target))
        {
            Toggle();
        }
        return new StackPanel
        {
            Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { expand, link } }, descendants }
        };
    }
}
