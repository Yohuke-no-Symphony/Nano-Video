using NanoVideo.Core.Projects;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

internal sealed class VideoDecoder(string path, MediaInfo info, HardwareMode mode) : IDisposable
{
    private NativeVideoDecoder? native;
    private readonly Lock gate = new();
    private readonly Stack<byte[]> spare = new(VideoSource.WINDOW_FRAMES);
    private bool disposed;

    internal string? Backend => native?.Backend;
    internal string? FallbackReason => native?.FallbackReason;

    internal Task<(VideoFrame? Frame, bool Skipped)> NextAsync(double? seek, double upperBound, CancellationToken token)
    {
        return Task.Run(() =>
        {
            var opening = native == null;
            native ??= new(path, (int)mode);
            using var interrupt = token.Register(native.Cancel);
            if (opening)
            {
                native.Open(info.VideoStreamIndex, info.Rotation);
                if (seek == 0)
                {
                    seek = null;
                }
            }
            var pixels = RentPixels();
            var skipped = false;
            var seconds = seek is null
                ? native.ReadForward(pixels, info.Width, info.Height, upperBound, out skipped)
                : native.Read(pixels, info.Width, info.Height, seek);
            token.ThrowIfCancellationRequested();
            return (seconds.HasValue ? new VideoFrame(info.Width, info.Height, seconds.Value, pixels) : null, skipped);
        }, token);
    }

    private byte[] RentPixels()
    {
        lock (gate)
        {
            if (spare.TryPop(out var pixels))
            {
                return pixels;
            }
        }
        return GC.AllocateUninitializedArray<byte>(checked(info.Width * info.Height * 4));
    }

    // Catching up can evict both ends of a presentation window. Only the last reader returns each buffer.
    internal void Recycle(byte[] pixels)
    {
        lock (gate)
        {
            if (!disposed && spare.Count < VideoSource.WINDOW_FRAMES)
            {
                spare.Push(pixels);
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            spare.Clear();
        }
        native?.Dispose();
    }
}
