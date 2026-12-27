using Avalonia.Media;

namespace VisualMusic.Desktop.Views;

internal static class WaveArtwork
{
    public static StreamGeometry Ribbon { get; } = CreateRibbon();

    private static StreamGeometry CreateRibbon()
    {
        var geometry = new StreamGeometry();
        using var path = geometry.Open();
        const int INTERVALS = 40;
        for (var i = 0; i <= INTERVALS; i++)
        {
            var t = (double)i / INTERVALS;
            path.BeginFigure(new(-4, 338 - 95 * t), false);
            path.CubicBezierTo(new(157, 358 + 92 * t), new(193, 60 + 345 * t), new(380, 296 + 20 * t));
            path.CubicBezierTo(new(614, 581 - 542 * t), new(658, -144 + 184 * t), new(805, 188 + 113 * t));
            path.CubicBezierTo(new(877, 342 + 81 * t), new(928, 346 - 91 * t), new(964, 288 - 114 * t));
            path.EndFigure(false);
        }

        return geometry;
    }
}
