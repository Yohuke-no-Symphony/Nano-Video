using NanoVideo.Core.Projects;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

internal sealed class VideoDecoder(string path, MediaInfo info, HardwareMode mode) : IDisposable
{
    private NativeVideoDecoder? native;

    internal string? Backend => native?.Backend;
    internal string? FallbackReason => native?.FallbackReason;

    internal Task<VideoFrame?> NextAsync(double? seek, CancellationToken token)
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
            var pixels = GC.AllocateUninitializedArray<byte>(checked(info.Width * info.Height * 4));
            var seconds = native.Read(pixels, info.Width, info.Height, seek);
            token.ThrowIfCancellationRequested();
            return seconds.HasValue ? new VideoFrame(info.Width, info.Height, seconds.Value, pixels) : null;
        }, token);
    }

    public void Dispose() => native?.Dispose();
}
