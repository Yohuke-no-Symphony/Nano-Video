using Avalonia;

namespace NanoVideo.Desktop.Workbench;

internal sealed record DetachedLayout(LayoutNode Content, double X, double Y, double Width, double Height, double Scale)
{
    private WindowPlacement Placement => new(X, Y, Width, Height, Scale);

    public bool IsValid(HashSet<WorkbenchPanel> seen, HashSet<string> editorIds)
    {
        return Content is not null && Content.IsValid(seen, editorIds) && Placement.IsValid;
    }

    public DetachedLayout Fit(IEnumerable<(PixelRect Area, double Scale)> screens)
    {
        var fit = Placement.Fit(screens, new(240, 160));
        return this with { X = fit.X, Y = fit.Y, Width = fit.Width, Height = fit.Height, Scale = fit.Scale };
    }
}
