using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class ComponentBrowser : UserControl
{
    private readonly Func<ComponentChoice[]> options;
    private string[] path = [];
    private ComponentChoice[] items = [];

    public ComponentBrowser(Func<ComponentChoice[]> options)
    {
        this.options = options;
        InitializeComponent();
        Query.TextChanged += (_, _) => Refresh();
        AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
        Entries.AddHandler(PointerReleasedEvent, (_, args) =>
        {
            if (args.InitialPressMouseButton == MouseButton.Left &&
                (args.Source as Control)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is ComponentChoice item)
            {
                Activate(item);
                args.Handled = true;
            }
        }, RoutingStrategies.Bubble, true);
    }

    internal event Action? Close;
    internal IReadOnlyList<ComponentChoice> Choices => items;

    internal void Open()
    {
        path = [];
        Query.Text = "";
        items = options();
        Refresh();
        Dispatcher.UIThread.Post(() => Query.Focus(), DispatcherPriority.Loaded);
    }

    private void Navigate(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Down or Key.Up)
        {
            if (Entries.ItemCount > 0)
            {
                Entries.SelectedIndex = (Entries.SelectedIndex + Entries.ItemCount + (e.Key == Key.Down ? 1 : -1)) % Entries.ItemCount;
                Entries.ScrollIntoView(Entries.SelectedIndex);
            }
        }
        else if ((e.Key is Key.Left or Key.Back) && string.IsNullOrEmpty(Query.Text) && path.Length > 0)
        {
            Back(this, e);
        }
        else if (e.Key == Key.Enter || e.Key == Key.Right && string.IsNullOrEmpty(Query.Text) &&
            Entries.SelectedItem is ComponentChoice { Folder: true })
        {
            if (Entries.SelectedItem is ComponentChoice choice)
            {
                Activate(choice);
            }
        }
        else if (e.Key == Key.Escape)
        {
            Close?.Invoke();
        }
        else
        {
            return;
        }
        e.Handled = true;
    }

    private void Back(object? sender, RoutedEventArgs e)
    {
        if (path.Length > 0)
        {
            var last = path[^1];
            path = path[..^1];
            Refresh();
            Entries.SelectedItem = Entries.Items.OfType<ComponentChoice>().FirstOrDefault(item => item.Name == last && item.Folder);
            Query.Focus();
        }
    }

    internal void Activate(ComponentChoice item)
    {
        if (!item.Available)
        {
            return;
        }
        if (item.Attach is { } add)
        {
            Close?.Invoke();
            add();
        }
        else
        {
            path = item.Path;
            Refresh();
            Query.Focus();
        }
    }

    private void Refresh()
    {
        var query = Query.Text?.Trim() ?? "";
        ParentFolder.IsVisible = path.Length > 0 && query.Length == 0;
        Trail.Text = string.Join(" / ", path);
        var candidates = query.Length > 0
            ? items.Where(item => item.SearchText.Contains(query, StringComparison.CurrentCultureIgnoreCase))
                .Select(item => item with { Source = string.Join(" / ", item.Path[..^1].Append(item.Source).Where(s => !string.IsNullOrEmpty(s))) })
            : items.Where(item => item.Path.Length > path.Length && item.Path.Take(path.Length).SequenceEqual(path))
                .GroupBy(item => item.Path[path.Length]).SelectMany(group =>
                {
                    var leaves = group.Where(item => item.Path.Length == path.Length + 1);
                    return group.Any(item => item.Path.Length > path.Length + 1)
                        ? leaves.Prepend(new("", [.. path, group.Key], "Folder")) : leaves;
                });
        Entries.ItemsSource = candidates.OrderByDescending(item => item.Folder).ThenBy(item => item.Name).ToArray();
        Empty.IsVisible = Entries.ItemCount == 0;
        Entries.SelectedIndex = Entries.ItemCount == 0 ? -1 : 0;
        if (Entries.ItemCount > 0)
        {
            Entries.ScrollIntoView(0);
        }
    }
}
