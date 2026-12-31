using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace NanoVideo.Desktop.Assets;

internal sealed class AssetGridPanel : VirtualizingPanel
{
    public const double ROW_HEIGHT = 26;

    public static readonly StyledProperty<double> IconSizeProperty =
        AvaloniaProperty.Register<AssetGridPanel, double>(nameof(IconSize), AssetTreeViewModel.LIST_SIZE);

    private readonly Dictionary<int, Control> realized = [];
    private readonly Stack<Control> recycled = [];
    private Rect viewport;
    private int columns = 1;
    private double cellWidth;
    private double cellHeight;

    static AssetGridPanel()
    {
        AffectsMeasure<AssetGridPanel>(IconSizeProperty);
    }

    public AssetGridPanel()
    {
        EffectiveViewportChanged += (_, e) =>
        {
            var previous = viewport;
            viewport = e.EffectiveViewport;
            if (cellHeight == 0 || RowRange(previous) != RowRange(viewport))
            {
                InvalidateMeasure();
            }
        };
    }

    public double IconSize
    {
        get => GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    private bool IsList => IconSize <= AssetTreeViewModel.LIST_SIZE;

    private (int First, int End) RowRange(Rect bounds) =>
        (Math.Max(0, (int)Math.Floor(bounds.Top / cellHeight) - 1), (int)Math.Ceiling(bounds.Bottom / cellHeight) + 1);

    protected override Size MeasureOverride(Size availableSize)
    {
        // Reserve room for the file name at small sizes. Each tile has a 2px margin,
        // 3px padding and a 20px caption in AssetTreeView.
        var minimumWidth = Math.Max(68, IconSize + 12);
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : minimumWidth;
        columns = IsList ? 1 : Math.Max(1, (int)(width / minimumWidth));
        cellWidth = width / columns;
        cellHeight = IsList ? ROW_HEIGHT : Math.Min(IconSize, Math.Max(0, cellWidth - 10)) + 30;
        var rowCount = (Items.Count + columns - 1) / columns;
        var (firstRow, endRow) = RowRange(viewport);
        var first = firstRow * columns;
        var end = Math.Min(Items.Count, endRow * columns);
        foreach (var (index, cell) in realized)
        {
            if ((index < first || index >= end) && !cell.IsKeyboardFocusWithin)
            {
                Recycle(index, cell);
            }
            else if (cell.IsKeyboardFocusWithin)
            {
                cell.Measure(new(cellWidth, cellHeight));
            }
        }
        for (var index = first; index < end; index++)
        {
            Realize(index).Measure(new(cellWidth, cellHeight));
        }
        return new(width, rowCount * cellHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var (index, cell) in realized)
        {
            cell.Arrange(CellBounds(index));
        }
        return finalSize;
    }

    private Rect CellBounds(int index) =>
        new(index % columns * cellWidth, index / columns * cellHeight, cellWidth, cellHeight);

    private Control Realize(int index)
    {
        if (realized.TryGetValue(index, out var cell))
        {
            return cell;
        }
        // The tree always supplies AssetTreeRow, so each list can recycle a single container type.
        var generator = ItemContainerGenerator!;
        var item = Items[index];
        generator.NeedsContainer(item, index, out var key);
        var reused = recycled.TryPop(out var previous);
        cell = previous ?? generator.CreateContainer(item, index, key);
        realized.Add(index, cell);
        if (reused)
        {
            cell.IsVisible = true;
        }
        generator.PrepareItemContainer(cell, item, index);
        if (!reused)
        {
            AddInternalChild(cell);
        }
        generator.ItemContainerPrepared(cell, item, index);
        return cell;
    }

    private void Recycle(int index, Control cell)
    {
        realized.Remove(index);
        cell.IsVisible = false;
        ItemContainerGenerator!.ClearItemContainer(cell);
        recycled.Push(cell);
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        foreach (var (index, cell) in realized)
        {
            Recycle(index, cell);
        }
        // Rows can reference an entire previous project through their dependencies.
        foreach (var cell in recycled)
        {
            cell.DataContext = null;
        }
        base.OnItemsChanged(items, e);
        InvalidateMeasure();
    }

    protected override Control? ContainerFromIndex(int index) => realized.GetValueOrDefault(index);

    protected override int IndexFromContainer(Control container)
    {
        foreach (var (index, cell) in realized)
        {
            if (cell == container)
            {
                return index;
            }
        }
        return -1;
    }

    protected override IEnumerable<Control> GetRealizedContainers() => realized.Values;

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Items.Count || cellHeight == 0)
        {
            return null;
        }
        var cell = Realize(index);
        cell.Measure(new(cellWidth, cellHeight));
        cell.Arrange(CellBounds(index));
        cell.BringIntoView();
        return cell;
    }

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        // The tree handles horizontal arrows for expanding folders and moving to the parent.
        if (IsList && direction is NavigationDirection.Left or NavigationDirection.Right)
        {
            return null;
        }
        var index = from is Control control ? IndexFromContainer(control) : -1;
        var last = Items.Count - 1;
        if (index < 0)
        {
            return ScrollIntoView(direction is NavigationDirection.Last or NavigationDirection.Previous
                or NavigationDirection.Left or NavigationDirection.Up or NavigationDirection.PageUp ? last : 0);
        }
        var page = Math.Max(1, (int)(viewport.Height / cellHeight)) * columns;
        var target = direction switch
        {
            NavigationDirection.First => 0,
            NavigationDirection.Last => last,
            NavigationDirection.Previous or NavigationDirection.Left => index - 1,
            NavigationDirection.Next or NavigationDirection.Right => index + 1,
            NavigationDirection.Up => index - columns,
            NavigationDirection.Down => index + columns,
            NavigationDirection.PageUp => Math.Max(0, index - page),
            NavigationDirection.PageDown => Math.Min(last, index + page),
            _ => index
        };
        if (wrap && (target < 0 || target > last))
        {
            target = target < 0 ? last : 0;
        }
        return ScrollIntoView(target);
    }
}
