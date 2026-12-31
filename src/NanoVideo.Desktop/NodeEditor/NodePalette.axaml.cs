using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class NodePalette : UserControl
{
    private readonly Stack<NodePaletteEntry> path = new();
    private readonly Action<NodePaletteEntry> add;
    private readonly NodePaletteEntry root;
    private int cursor;

    public NodePalette(NodePaletteEntry root, Action<NodePaletteEntry> add)
    {
        this.add = add;
        this.root = root;
        InitializeComponent();
        path.Push(root);
        GoBack.Click += (_, _) => Back();
        SearchBox.TextChanged += (_, _) => Refresh();
        AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
        Refresh();
    }

    internal void BeginSearch() => SearchBox.Focus();

    private void Back()
    {
        if (Filtering)
        {
            SearchBox.Text = "";
        }
        else if (path.Count > 1)
        {
            path.Pop();
        }
        Refresh();
        BeginSearch();
    }

    private bool Filtering => !string.IsNullOrWhiteSpace(SearchBox.Text);

    private void Choose(NodePaletteEntry item)
    {
        if (item.Kind is null)
        {
            path.Push(item);
            Refresh();
            BeginSearch();
            return;
        }
        add(item);
    }

    private void Navigate(object? sender, KeyEventArgs e)
    {
        if ((e.Key is Key.Left or Key.Back) && !Filtering && path.Count > 1)
        {
            Back();
        }
        else if (Rows.Children.Count > 0 && e.Key is Key.Up or Key.Down)
        {
            Select((cursor + Rows.Children.Count + (e.Key == Key.Up ? -1 : 1)) % Rows.Children.Count);
            Rows.Children[cursor].BringIntoView();
        }
        else if (Rows.Children.Count > 0 && Rows.Children[cursor].Tag is NodePaletteEntry current
                 && (e.Key == Key.Enter || e.Key == Key.Right && current.Kind is null))
        {
            Choose(current);
        }
        else
        {
            return;
        }
        e.Handled = true;
    }

    private void Select(int index)
    {
        if (cursor >= 0 && cursor < Rows.Children.Count)
        {
            Rows.Children[cursor].Classes.Remove("selected");
        }
        cursor = index;
        Rows.Children[cursor].Classes.Add("selected");
    }

    private void Refresh()
    {
        Rows.Children.Clear();
        Scroll.Offset = default;
        var category = path.Peek();
        GoBack.IsVisible = Filtering || path.Count > 1;
        Heading.Text = Filtering ? UiLanguage.Get("NodePaletteResults") : category.Title;
        Heading.Margin = new(GoBack.IsVisible ? 0 : 7, 4);
        var items = Filtering ? root.Search(SearchBox.Text!.Trim()) : category.Children;
        var template = (IDataTemplate)Resources["Choice"]!;
        foreach (var item in items)
        {
            var button = (Button)template.Build(item)!;
            button.DataContext = item;
            button.Tag = item;
            var index = Rows.Children.Count;
            button.Click += (_, _) => Choose(item);
            button.PointerEntered += (_, _) => Select(index);
            Rows.Children.Add(button);
        }
        if (Rows.Children.Count > 0)
        {
            Select(0);
        }
        else
        {
            Rows.Children.Add(new TextBlock { Text = UiLanguage.Get("NodePaletteEmpty"), Margin = new(7, 12) });
        }
    }
}
