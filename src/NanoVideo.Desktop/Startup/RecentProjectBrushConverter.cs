using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Styling;

namespace NanoVideo.Desktop.Startup;

internal sealed class RecentProjectBrushConverter : IMultiValueConverter
{
    public object Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [RecentProjectRow row, ThemeVariant theme])
        {
            return AvaloniaProperty.UnsetValue;
        }
        var dark = theme == ThemeVariant.Dark;
        if (parameter is "Text")
        {
            return dark ? Brushes.White : Brushes.Black;
        }
        if (row.Missing)
        {
            return dark ? Brushes.DimGray : Brushes.Gainsboro;
        }
        return dark ? row.Icon.Dark : row.Icon.Light;
    }
}
