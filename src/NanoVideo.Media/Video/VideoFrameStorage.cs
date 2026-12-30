namespace NanoVideo.Media;

// 缓存、正在录制的命令和 Skia 图像各持有一次引用。公开快照可能被无限期保留，永远不能回收它的数组。
internal sealed class VideoFrameStorage(VideoFrame frame, Action<byte[]>? recycle = null)
{
    private int references = 1;
    private Action<byte[]>? returnBuffer = recycle;

    internal VideoFrame Frame { get; } = frame;
    internal double Seconds => Frame.Seconds;

    internal VideoFrameStorage Retain()
    {
        Interlocked.Increment(ref references);
        return this;
    }

    internal void Release()
    {
        if (Interlocked.Decrement(ref references) == 0)
        {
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
