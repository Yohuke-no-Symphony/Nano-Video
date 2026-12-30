using NanoVideo.Media;

namespace NanoVideo.Pipeline;

// 接管 AcquireFrameAsync 返回的引用。录制完成后，已写入 SKPicture 的图像另有自己的像素引用。
internal sealed class PreviewVideoLease : IDisposable
{
    private List<VideoFrameStorage>? decoded;

    internal void Hold(VideoFrameStorage frame) => (decoded ??= []).Add(frame);

    public void Dispose()
    {
        if (decoded is null)
        {
            return;
        }
        foreach (var frame in decoded)
        {
            frame.Release();
        }
        decoded = null;
    }
}
