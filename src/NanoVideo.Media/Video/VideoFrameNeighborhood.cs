using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

internal sealed class VideoFrameNeighborhood(long budget) : IDisposable
{
    private readonly Lock gate = new();
    private NativeVideoNeighborhood? cache;
    private bool disposed;

    internal NativeVideoNeighborhood? Frames
    {
        get
        {
            lock (gate)
            {
                return disposed || budget == 0 ? null : cache ??= new(budget);
            }
        }
    }

    private (long Bytes, long Stored, long Hits) Usage
    {
        get
        {
            lock (gate)
            {
                return cache?.Usage ?? default;
            }
        }
    }

    internal long Bytes => Usage.Bytes;
    internal long Hits => Usage.Hits;
    internal long StoredFrames => Usage.Stored;

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            cache?.Dispose();
            cache = null;
        }
    }
}
