using Avalonia.Controls;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal readonly record struct WorkbenchPalette(Control Owner)
{
    public IBrush Background => Brush("Background", Brushes.Black);
    public IBrush Surface => Brush("Surface", Brushes.DimGray);
    public IBrush Border => Brush("Border", Brushes.Gray);
    public IBrush Selection => Brush("ListSelection", Brushes.SlateGray);
    public IBrush Accent => Brush("Accent", Brushes.Turquoise);
    public IBrush Text => Brush("Text", Brushes.White);
    public IBrush Muted => Brush("Muted", Brushes.LightGray);

    public IBrush Brush(string token, IBrush fallback) =>
        Owner.TryFindResource("Workbench" + token, Owner.ActualThemeVariant, out var value) && value is IBrush brush
            ? brush : fallback;
}
