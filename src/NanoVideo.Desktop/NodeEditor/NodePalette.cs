using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed class NodePalette : UserControl
{
    private readonly Stack<NodePaletteEntry> path = new();
    private readonly TextBlock heading = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button back;
    private readonly StackPanel rows = new() { Spacing = 1 };
    private readonly TextBox search = new()
    {
        InnerLeftContent = new WorkbenchIcon
        {
            Kind = "Search", Margin = new(8, 0, 0, 0), Width = 16, Height = 16, IsHitTestVisible = false
        }
    };
    private readonly ScrollViewer scroll;
    private readonly Action<NodePaletteEntry> add;
    private readonly NodePaletteEntry root;
    private int cursor;

    public NodePalette(NodePaletteEntry root, Action<NodePaletteEntry> add)
    {
        this.add = add;
        this.root = root;
        Width = 252;
        path.Push(root);
        UiLanguage.Bind(search, TextBox.PlaceholderTextProperty, "NodePaletteSearch");
        back = WorkbenchIcon.Button("Undo", "GoStart", Back);
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { back, heading } };
        scroll = new() { Content = rows, MaxHeight = 292, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        Content = new StackPanel { Spacing = 5, Children = { search, header, scroll } };
        search.TextChanged += (_, _) => Refresh();
        AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
        Refresh();
    }

    internal void BeginSearch() => search.Focus();

    private void Back()
    {
        if (Filtering)
        {
            search.Text = "";
        }
        else if (path.Count > 1)
        {
            path.Pop();
        }
        Refresh();
        BeginSearch();
    }

    private bool Filtering => !string.IsNullOrWhiteSpace(search.Text);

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
        else if (rows.Children.Count > 0 && e.Key is Key.Up or Key.Down)
        {
            Select((cursor + rows.Children.Count + (e.Key == Key.Up ? -1 : 1)) % rows.Children.Count);
            rows.Children[cursor].BringIntoView();
        }
        else if (rows.Children.Count > 0 && rows.Children[cursor].Tag is NodePaletteEntry current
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
        if (cursor >= 0 && cursor < rows.Children.Count)
        {
            rows.Children[cursor].Classes.Remove("selected");
        }
        cursor = index;
        rows.Children[cursor].Classes.Add("selected");
    }

    private void Refresh()
    {
        rows.Children.Clear();
        scroll.Offset = default;
        var category = path.Peek();
        back.IsVisible = Filtering || path.Count > 1;
        heading.Text = Filtering ? UiLanguage.Get("NodePaletteResults") : category.Title;
        heading.Margin = new(back.IsVisible ? 0 : 7, 4);
        var items = Filtering ? root.Search(search.Text!.Trim()) : category.Children;
        foreach (var item in items)
        {
            var caption = WorkbenchIcon.Caption(item.Icon, item.Title, 13);
            var content = new Grid { ColumnDefinitions = new("*,Auto"), Children = { caption } };
            if (item.Kind is null)
            {
                var arrow = WorkbenchMenu.Icon("ChevronRight");
                Grid.SetColumn(arrow, 1);
                content.Children.Add(arrow);
            }
            var button = new Button
            {
                Tag = item, Content = content, Classes = { "menu-entry" }, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            var index = rows.Children.Count;
            button.Click += (_, _) => Choose(item);
            button.PointerEntered += (_, _) => Select(index);
            rows.Children.Add(button);
        }
        if (rows.Children.Count > 0)
        {
            Select(0);
        }
        else
        {
            rows.Children.Add(new TextBlock { Text = UiLanguage.Get("NodePaletteEmpty"), Margin = new(7, 12) });
        }
    }
}
