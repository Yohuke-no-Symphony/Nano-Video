using System.Diagnostics;
using NanoVideo.Media.Interop;

namespace NanoVideo.Export;

// Encoder configuration only depends on the frozen output settings. Audio can still change the final duration.
internal sealed class ExportEncoder : IDisposable
{
    private ExportEncoder(VideoEncoderHandle handle, bool usesTextures)
    {
        Handle = handle;
        UsesTextures = usesTextures;
    }

    internal VideoEncoderHandle Handle { get; }
    internal bool UsesTextures { get; }
    internal static bool SupportsGpuQueue => VideoEncoderHandle.SupportsGpuQueue;

    internal static void PrepareTransfer(ExportProfile? profile)
    {
        var start = Stopwatch.GetTimestamp();
        var ready = NativeVideoDecoder.PrepareTransfer();
        if (profile is not null)
        {
            profile.TransferStarted = start;
            profile.TransferPrepared = ready;
            profile.Transfer = Stopwatch.GetElapsedTime(start);
        }
    }

    internal static ExportEncoder Open(string folder, VideoExportSettings settings, nint device, ExportProfile? profile)
    {
        var width = settings.Geometry.Width;
        var height = settings.Geometry.Height;
        var rate = settings.FrameRate;
        var started = Stopwatch.GetTimestamp();
        if (device != 0)
        {
            try
            {
                var gpu = VideoEncoderHandle.OpenGpu(Path.Combine(folder, "gpu.nut"), width, height, rate.Numerator,
                    rate.Denominator, (int)settings.Codec, (int)settings.EncodeMode, (int)settings.Container,
                    (int)settings.RateControl, settings.Quality, settings.VideoBitrate, settings.Speed, settings.Alpha, device);
                return Record(gpu, true);
            }
            catch (Exception error) when (error is InvalidDataException or EntryPointNotFoundException)
            {
                // No frame has been evaluated. Preserve the requested encoder policy on the pixel input path.
                if (profile is not null)
                {
                    profile.GpuFallbackReason = error.Message;
                }
            }
        }
        var encoder = VideoEncoderHandle.Open(Path.Combine(folder, "video.nut"), width, height, rate.Numerator,
            rate.Denominator, (int)settings.Codec, (int)settings.EncodeMode, (int)settings.Container,
            (int)settings.RateControl, settings.Quality, settings.VideoBitrate, settings.Speed, settings.Alpha);
        return Record(encoder, false);

        ExportEncoder Record(VideoEncoderHandle handle, bool usesTextures)
        {
            if (profile is not null)
            {
                profile.Encoder = handle.Backend;
                profile.Open = Stopwatch.GetElapsedTime(started);
                profile.OpenStarted = started;
            }
            return new(handle, usesTextures);
        }
    }

    public void Dispose() => Handle.Dispose();
}
