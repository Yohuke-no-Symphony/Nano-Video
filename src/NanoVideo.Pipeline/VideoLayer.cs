using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Pipeline;

// 没有缩放、裁剪或变换的视频层可以直接提供材质输入。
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
