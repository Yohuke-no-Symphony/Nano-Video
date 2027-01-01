using NanoVideo.Core.Projects;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

// The cache, recording and Skia image each own a reference. Public snapshots may live indefinitely, so never recycle their arrays.
internal sealed class VideoFrameStorage(VideoFrame frame, Action<byte[]>? recycle = null, NativeVideoTexture? texture = null)
{
    private int references = 1;
    private Action<byte[]>? returnBuffer = recycle;

    internal VideoFrame Frame { get; } = frame;
    internal nint Texture => texture?.DangerousGetHandle() ?? 0;
    internal VideoTime Seconds => Frame.Seconds;

    internal VideoFrameStorage Retain()
    {
        Interlocked.Increment(ref references);
        return this;
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref references) == 0)
        {
            texture?.Dispose();
            Interlocked.Exchange(ref returnBuffer, null)?.Invoke(Frame.Bgra);
        }
    }

    internal VideoFrame Publish()
    {
        Interlocked.Exchange(ref returnBuffer, null);
        Release();
        return Frame;
    }
}
