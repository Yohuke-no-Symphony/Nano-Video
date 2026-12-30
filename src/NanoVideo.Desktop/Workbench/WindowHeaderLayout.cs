using Avalonia;
using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed class WindowHeaderLayout : Grid
{
    internal TextBlock Caption { get; set; } = null!;

    protected override Size ArrangeOverride(Size finalSize)
    {
        var result = base.ArrangeOverride(finalSize);
        var start = ColumnDefinitions[0].ActualWidth;
        var available = ColumnDefinitions[1].ActualWidth;
        var width = Math.Min(available, Caption.DesiredSize.Width);
        var center = (finalSize.Width + Margin.Right - Margin.Left) / 2;
        var left = Math.Clamp(center - width / 2, start, start + (available - width));
        Caption.Arrange(new Rect(left, 0, width, RowDefinitions[0].ActualHeight));
        return result;
    }
}
