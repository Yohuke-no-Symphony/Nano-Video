using NanoVideo.Core.Projects;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

internal sealed class VideoDecoder(string path, MediaInfo info, HardwareMode mode, nint device) : IDisposable
{
    private NativeVideoDecoder? native;
    private readonly Lock gate = new();
    private readonly Stack<byte[]> spare = new(VideoSource.WINDOW_FRAMES);
    private bool disposed;

    internal string? Backend => native?.Backend;
    internal string? FallbackReason => native?.FallbackReason;

    internal bool HasKeyframeBetween(double after, double through) =>
        native?.HasKeyframeBetween(after, through) == true;

    internal Task<(VideoFrameStorage? Frame, bool Skipped, double? End, bool Hit)> NextAsync(double? seek, double upperBound,
        CancellationToken token, CancellationToken superseded, VideoFrameNeighborhood? neighbors)
    {
        return Task.Run(() =>
        {
            var opening = native == null;
            native ??= new(path, (int)mode);
            using var interrupt = token.Register(native.Cancel);
            if (opening)
            {
                native.Open(info.VideoStreamIndex, info.Rotation, device);
                if (seek == 0)
                {
                    seek = null;
                }
            }
            var pixels = RentPixels();
            NativeVideoTexture? texture = null;
            try
            {
                var seconds = device != 0
                    ? native.ReadTextureWindow(pixels, info.Width, info.Height, seek, upperBound,
                        OperatingSystem.IsMacOS() ? neighbors?.Frames : null, out var skipped, out var end, out var hit,
                        out texture, superseded)
                    : native.ReadWindow(pixels, info.Width, info.Height, seek, upperBound, neighbors?.Frames,
                        out skipped, out end, out hit, superseded);
                token.ThrowIfCancellationRequested();
                if (!seconds.HasValue)
                {
                    return ((VideoFrameStorage?)null, skipped, end, false);
                }
                var frame = new VideoFrame(info.Width, info.Height, seconds.Value, texture is null ? pixels : []);
                var storage = new VideoFrameStorage(frame, texture is null ? Recycle : null, texture);
                if (texture is null)
                {
                    pixels = null;
                }
                texture = null;
                return (storage, skipped, end, hit);
            }
            finally
            {
                texture?.Dispose();
                if (pixels is not null)
                {
                    Recycle(pixels);
                }
            }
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
