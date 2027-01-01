using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

// A CPU reader and a texture reader have independent cursors and presentation intervals.
internal sealed class VideoDecodeWindow(nint device) : IDisposable
{
    internal nint Device { get; } = device;
    internal LinkedList<VideoFrameStorage> Cache { get; } = [];
    internal VideoDecoder? Decoder { get; set; }
    internal VideoTime? TailEnd { get; set; }
    internal bool Ended { get; set; }

    internal bool NeedsFrame(VideoTime seconds, VideoTime upperBound, bool next, bool prefetchAdjacent)
    {
        if (Ended)
        {
            return false;
        }
        if (Cache.Last is not { } last)
        {
            return true;
        }
        // A retained native neighbor gives the exact interval without downloading another image.
        // Sequential prefetch still prepares that neighbor, even when the current interval is known.
        if (!prefetchAdjacent && TailEnd.HasValue)
        {
            return upperBound >= TailEnd.Value;
        }
        return next ? last.Value.Seconds <= upperBound : last.Value.Seconds < seconds - VideoSource.PTS_ROUNDING_SECONDS;
    }

    internal void EvictFirst()
    {
        Cache.First!.Value.Release();
        Cache.RemoveFirst();
    }

    internal void ClearCache()
    {
        foreach (var frame in Cache)
        {
            frame.Release();
        }
        Cache.Clear();
        TailEnd = null;
    }

    public void Dispose()
    {
        ClearCache();
        Decoder?.Dispose();
        Decoder = null;
        Ended = false;
    }
}
