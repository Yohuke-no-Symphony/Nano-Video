using System.Diagnostics;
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
        CancellationToken token, CancellationToken superseded, VideoFrameNeighborhood? neighbors, VideoReadTiming? timing)
    {
        var queued = timing is null ? 0 : Stopwatch.GetTimestamp();
        return Task.Run(() =>
        {
            if (timing is not null)
            {
                timing.WorkerQueueMs += Stopwatch.GetElapsedTime(queued).TotalMilliseconds;
            }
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
                var started = timing is null ? 0 : Stopwatch.GetTimestamp();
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
                if (timing is not null)
                {
                    timing.NativeMs += Stopwatch.GetElapsedTime(started).TotalMilliseconds;
                    timing.Path = hit ? "neighbor" : seek.HasValue || timing.Seeks > 0 ? "seek" : "forward";
                    if (!hit && seek.HasValue)
                    {
                        timing.Seeks++;
                    }
                    if (native.LastReadTiming(upperBound) is { } stages)
                    {
                        timing.SeekMs = (timing.SeekMs ?? 0) + stages.SeekMs;
                        timing.CodecMs = (timing.CodecMs ?? 0) + stages.CodecMs;
                        timing.ConversionMs = (timing.ConversionMs ?? 0) + stages.ConversionMs;
                        timing.IndexedKeyframeSeconds = stages.Keyframe;
                    }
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
