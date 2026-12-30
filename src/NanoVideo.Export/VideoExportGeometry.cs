namespace NanoVideo.Export;

public sealed record VideoExportGeometry(int Width, int Height, ExportFit Fit = ExportFit.Contain)
{
    public (double X, double Y, double Width, double Height) Place(int sourceWidth, int sourceHeight)
    {
        if (Fit == ExportFit.Stretch)
        {
            return (0, 0, Width, Height);
        }
        var x = Width / (double)sourceWidth;
        var y = Height / (double)sourceHeight;
        var scale = Fit == ExportFit.Cover ? Math.Max(x, y) : Math.Min(x, y);
        var w = sourceWidth * scale;
        var h = sourceHeight * scale;
        return ((Width - w) / 2, (Height - h) / 2, w, h);
    }
}
