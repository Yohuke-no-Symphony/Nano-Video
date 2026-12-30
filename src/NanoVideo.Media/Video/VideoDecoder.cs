using NanoVideo.Core.Projects;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

internal sealed class VideoDecoder(string path, MediaInfo info, HardwareMode mode) : IDisposable
{
    private NativeVideoDecoder? native;
    private byte[]? spare;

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
            var pixels = Interlocked.Exchange(ref spare, null) ??
                GC.AllocateUninitializedArray<byte>(checked(info.Width * info.Height * 4));
            var skipped = false;
            var seconds = seek is null
                ? native.ReadForward(pixels, info.Width, info.Height, upperBound, out skipped)
                : native.Read(pixels, info.Width, info.Height, seek);
            token.ThrowIfCancellationRequested();
            return (seconds.HasValue ? new VideoFrame(info.Width, info.Height, seconds.Value, pixels) : null, skipped);
        }, token);
    }

    // Decoder dimensions stay fixed. Retain just one released buffer so history cannot pin extra frames.
    internal void Recycle(byte[] pixels) => Interlocked.CompareExchange(ref spare, pixels, null);

    public void Dispose()
    {
        native?.Dispose();
        Interlocked.Exchange(ref spare, null);
    }
}
