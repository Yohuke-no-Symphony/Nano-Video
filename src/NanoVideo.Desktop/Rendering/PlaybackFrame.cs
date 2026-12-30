using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PlaybackFrame(PreviewRequest request, SKPicture picture)
{
    private int references = 1;

    internal PreviewRequest Request { get; } = request;
    internal SKPicture Picture { get; } = picture;
    internal bool Drawn { get; set; }

    // 只有队列持有该帧时才能借出。窗口和镜像可在不同的合成回调中同时使用它。
    internal void Retain() => Interlocked.Increment(ref references);

    internal void Release()
    {
        if (Interlocked.Decrement(ref references) == 0)
        {
            Picture.Dispose();
        }
    }
}
