using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class DockPanelClipConverter : IValueConverter
{
    public double Radius { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is Size size ? new RectangleGeometry(new Rect(size), Radius, Radius) : null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
