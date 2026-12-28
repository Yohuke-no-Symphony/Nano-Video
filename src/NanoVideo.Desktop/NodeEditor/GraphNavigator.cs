using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed class GraphNavigator : UserControl
{
    private readonly StackPanel trail = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly Button menu = new() { Name = "GraphTreeButton", Content = "☰", Classes = { "flat" } };
    private readonly Button up;
    private GraphAsset root = new(Guid.Empty, "", new([], []));
    private GraphAsset[] graphs = [];
    private Guid[] path = [];
    private UiLabel RootTitle => TransitionPresets.NameId(root) is { } id ? UiLanguage.Resource(id) : root.Name;

    public GraphNavigator()
    {
        IsVisible = false;
        UiLanguage.Bind(menu, ToolTip.TipProperty, "GraphTree");
        menu.Click += (_, _) => ShowTree();
        up = WorkbenchIcon.Button("Undo", "GoParent", () => Navigate?.Invoke(path[..^1]));
        up.Name = "GraphUp";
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
                new StackPanel { Margin = new(5, 0), Orientation = Orientation.Horizontal, Children = { menu, up } },
                strip
            }
        };
    }

    public event Action<Guid[]>? Navigate;
    internal Flyout? Tree { get; private set; }

    public void Update(GraphAsset origin, GraphAsset[] definitions, bool standalone, Guid[] current)
    {
        root = origin;
        graphs = definitions;
        path = current;
        IsVisible = standalone;
        up.IsVisible = path.Length > 0;
        trail.Children.Clear();
        if (!IsVisible)
        {
            return;
        }
        trail.Children.Add(Link(RootTitle, []));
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

    private Button Link(UiLabel text, Guid[] target, bool inMenu = false)
    {
        var button = new Button { Tag = target, Classes = { inMenu ? "menu-entry" : "flat" }, FontSize = 12 };
        if (inMenu)
        {
            button.Content = WorkbenchIcon.Caption("Graph", text, 13);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Classes.Set("selected", path.SequenceEqual(target));
        }
        else
        {
            text.Bind(button, ContentControl.ContentProperty);
            if (path.SequenceEqual(target))
            {
                button.Foreground = Brush.Parse("#73D8C1");
                button.Background = Brush.Parse("#2A403C");
            }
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
            Content = Branch(root, RootTitle, [], [])
        };
        Tree = new()
        {
            Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft,
            FlyoutPresenterClasses = { "workbench-menu" }
        };
        Tree.ShowAt(menu);
    }

    private Control Branch(GraphAsset asset, UiLabel text, Guid[] target, HashSet<Guid> ancestors)
    {
        var link = Link(text, target, inMenu: true);
        var children = asset.Graph.Nodes.Where(n => n.Kind == "Subgraph").ToArray();
        if (children.Length == 0)
        {
            link.Margin = new(28, 0, 0, 0);
            return link;
        }

        var descendants = new StackPanel { Margin = new(18, 0, 0, 0), IsVisible = false };
        var arrow = WorkbenchMenu.Icon("ChevronRight");
        var expand = new Button { Content = arrow, Classes = { "menu-entry" }, Width = 28, Padding = default };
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
                            Text = $"{title} · {UiLanguage.Get(definition is null ? "Missing" : "GraphCycle")}",
                            Foreground = Brush.Parse("#FF9993"), Margin = new(28, 5)
                        });
                        continue;
                    }
                    descendants.Children.Add(Branch(definition, title, [.. target, child.Id], seen));
                }
            }
            descendants.IsVisible = !descendants.IsVisible;
            arrow.Kind = descendants.IsVisible ? "ChevronDown" : "ChevronRight";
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
