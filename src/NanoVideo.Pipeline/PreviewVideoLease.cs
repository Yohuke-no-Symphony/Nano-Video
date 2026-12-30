using NanoVideo.Media;

namespace NanoVideo.Pipeline;

// Takes ownership of the reference returned by AcquireFrameAsync. Images recorded in SKPicture hold their own pixel references after recording.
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
