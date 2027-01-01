using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class GraphNavigator : UserControl
{
    private GraphAsset root = new(Guid.Empty, "", new([], []));
    private GraphAsset[] graphs = [];
    private Guid[] path = [];
    private UiLabel RootTitle => TransitionPresets.NameId(root) is { } id ? UiLanguage.Resource(id) : root.Name;

    public GraphNavigator()
    {
        InitializeComponent();
        GraphTreeButton.Click += (_, _) => ShowTree();
        GraphUp.Command = new RelayCommand(() => Navigate?.Invoke(path[..^1]));
    }

    public event Action<Guid[]>? Navigate;
    internal Flyout? Tree { get; private set; }

    public void Update(GraphAsset origin, GraphAsset[] definitions, bool standalone, Guid[] current)
    {
        root = origin;
        graphs = definitions;
        path = current;
        IsVisible = standalone;
        GraphUp.IsVisible = path.Length > 0;
        Trail.Children.Clear();
        if (!IsVisible)
        {
            return;
        }
        Trail.Children.Add(Link(RootTitle, []));
        var graph = root.Graph;
        for (var i = 0; i < path.Length; i++)
        {
            var item = graph.Nodes.First(node => node.Id == path[i]);
            Trail.Children.Add(WorkbenchIcon.Create("ChevronRight", 12));
            Trail.Children.Add(Link(Title(graph, item), path[..(i + 1)]));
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
                button.Classes.Add("current");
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
        var panel = (ScrollViewer)((IDataTemplate)Resources["GraphTree"]!).Build(null)!;
        panel.Content = Branch(root, RootTitle, [], []);
        Tree = new()
        {
            Content = panel, Placement = PlacementMode.BottomEdgeAlignedLeft,
            FlyoutPresenterClasses = { "workbench-menu" }
        };
        Tree.ShowAt(GraphTreeButton);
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

        var branch = new GraphBranch(link);
        var descendants = branch.Children;
        void Expand()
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
                            Foreground = WorkbenchTheme.Brush("WorkbenchError"), Margin = new(28, 5)
                        });
                        continue;
                    }
                    descendants.Children.Add(Branch(definition, title, [.. target, child.Id], seen));
                }
            }
        }
        branch.Expanding += Expand;
        if (path.AsSpan().StartsWith(target))
        {
            branch.Toggle();
        }
        return branch;
    }
}
