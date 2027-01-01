using Avalonia;

namespace NanoVideo.Desktop.Workbench;

internal sealed record WindowPlacement(double X, double Y, double Width, double Height, double Scale, bool Maximized = false)
{
    internal bool IsValid => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && Width > 0 &&
        double.IsFinite(Height) && Height > 0 && double.IsFinite(Scale) && Scale > 0;

    internal WindowPlacement Fit(IEnumerable<(PixelRect Area, double Scale)> screens, Size minimum)
    {
        // Screen bounds and window positions use physical pixels. Content dimensions use device-independent units.
        var original = new Rect(X, Y, Width * Scale, Height * Scale);
        var best = screens.Select(screen => (Bounds: screen.Area.ToRect(1), screen.Scale))
            .OrderByDescending(screen =>
            {
                var overlap = screen.Bounds.Intersect(original);
                return overlap.Width * overlap.Height;
            })
            .ThenBy(screen => Math.Pow(screen.Bounds.Center.X - original.Center.X, 2) + Math.Pow(screen.Bounds.Center.Y - original.Center.Y, 2))
            .FirstOrDefault();
        if (best.Scale <= 0)
        {
            return this;
        }

        var width = Math.Min(Math.Max(Width, minimum.Width), best.Bounds.Width / best.Scale);
        var height = Math.Min(Math.Max(Height, minimum.Height), best.Bounds.Height / best.Scale);
        return this with
        {
            Width = width,
            Height = height,
            Scale = best.Scale,
            X = Math.Clamp(X, best.Bounds.Left, Math.Max(best.Bounds.Left, best.Bounds.Right - width * best.Scale)),
            Y = Math.Clamp(Y, best.Bounds.Top, Math.Max(best.Bounds.Top, best.Bounds.Bottom - height * best.Scale))
        };
    }
}
