using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using NanoVideo.Export;

namespace NanoVideo.Desktop.Workbench;

internal sealed class ExportPreview : Control
{
    private static readonly IBrush light = Brush.Parse("#606367");
    private static readonly IBrush dark = Brush.Parse("#46494C");
    private Bitmap? frame;
    private VideoExportSettings? options;

    internal void ShowFrame(Bitmap? image)
    {
        frame?.Dispose();
        frame = image;
        InvalidateVisual();
    }

    internal void Configure(VideoExportSettings? settings)
    {
        options = settings;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        if (frame is null || options is null)
        {
            return;
        }
        var size = options.Geometry;
        var scale = Math.Min(Bounds.Width / size.Width, Bounds.Height / size.Height);
        var target = new Rect(Bounds.Size).CenterRect(new Rect(0, 0, size.Width * scale, size.Height * scale));
        using var clip = context.PushClip(target);
        context.FillRectangle(options.Alpha ? dark : Brushes.Black, target);
        if (options.Alpha)
        {
            const int TILE = 9;
            for (var y = 0; y * TILE < target.Height; y++)
            {
                for (var x = y % 2; x * TILE < target.Width; x += 2)
                {
                    context.FillRectangle(light, new Rect(target.X + x * TILE, target.Y + y * TILE, TILE, TILE));
                }
            }
        }
        var placed = size.Place(frame.PixelSize.Width, frame.PixelSize.Height);
        context.DrawImage(frame, new Rect(target.X + placed.X * scale, target.Y + placed.Y * scale,
            placed.Width * scale, placed.Height * scale));
    }
}
