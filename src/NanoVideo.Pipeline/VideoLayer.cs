using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Pipeline;

// Video layers without scaling, cropping or transforms can supply material inputs directly.
internal sealed class VideoLayer(VideoFrameStorage frame)
{
    internal SKSizeI Size => new(frame.Frame.Width, frame.Frame.Height);

    internal SKImage Borrow() => VideoPixels.Borrow(frame);

    internal void Draw(SKCanvas canvas)
    {
        using var image = Borrow();
        canvas.DrawImage(image, SKRect.Create(Size.Width, Size.Height), new SKSamplingOptions(SKFilterMode.Linear));
    }
}
