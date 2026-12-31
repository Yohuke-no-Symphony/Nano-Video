using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigPicture(Rect bounds, SKPicture picture, Point origin, float scale) : ICustomDrawOperation
{
    public Rect Bounds { get; } = bounds;
    public bool HitTest(Point point) => false;
    public bool Equals(ICustomDrawOperation? other) => ReferenceEquals(this, other);

    public void Render(ImmediateDrawingContext context)
    {
        using var lease = context.TryGetFeature<ISkiaSharpApiLeaseFeature>()?.Lease();
        if (lease is null)
        {
            return;
        }
        var canvas = lease.SkCanvas;
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.Translate((float)origin.X, (float)origin.Y);
        canvas.Scale(scale);
        canvas.DrawPicture(picture);
    }

    public void Dispose() => picture.Dispose();
}
