using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>Encode and mux complete BGRA frames in order. Another thread may request cancellation.</summary>
public sealed class VideoEncoderHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private const int CANCELLED = 4;
    private const int ERROR_CAPACITY = 2048;

    private VideoEncoderHandle() : base(true)
    {
    }

    public string Backend { get; private set; } = "";
    public string? FallbackReason { get; private set; }
    public static bool SupportsGpuQueue => NativeMethods.HasEncoderQueue;

    public long? FirstPacketTimestamp
    {
        get
        {
            // Relate the two monotonic clocks at query time so native loading and JIT do not skew startup.
            var age = NativeMethods.HasFirstPacketTime ? NativeMethods.EncoderFirstPacketAgeUs(this) : -1;
            var now = Stopwatch.GetTimestamp();
            return age < 0 ? null : now - (long)(age * (Stopwatch.Frequency / 1_000_000d));
        }
    }

    /// <summary>Initialize the encoder and report the selected backend and any fallback reason.</summary>
    public static VideoEncoderHandle Open(string videoPath, int width, int height, int fpsNumerator,
        int fpsDenominator, bool hevc, int mode) =>
        Open(videoPath, width, height, fpsNumerator, fpsDenominator, hevc ? 1 : 0, mode, 0, 0, 17, 0, 2, false);

    /// <summary>Open an H.264 or HEVC texture input session on an MTLDevice or ID3D11Device.</summary>
    public static VideoEncoderHandle OpenGpu(string videoPath, int width, int height, int fpsNumerator,
        int fpsDenominator, bool hevc, int mode, nint device) =>
        OpenGpu(videoPath, width, height, fpsNumerator, fpsDenominator, hevc ? 1 : 0, mode, 0, 0, 17, 0, 2, false, device);

    /// <summary>Create a session for the codec, container and rate control. Alpha input uses straight BGRA.</summary>
    public static VideoEncoderHandle Open(string path, int width, int height, int fpsNumerator, int fpsDenominator,
        int codec, int mode, int container, int rateControl, int quality, int videoBitrate, int speed, bool alpha) =>
        Create(path, new(width, height, fpsNumerator, fpsDenominator, codec, mode, container,
            rateControl, quality, videoBitrate, speed, alpha), null);

    /// <summary>Open a hardware-only texture input session on an MTLDevice or ID3D11Device.</summary>
    public static VideoEncoderHandle OpenGpu(string path, int width, int height, int fpsNumerator, int fpsDenominator,
        int codec, int mode, int container, int rateControl, int quality, int videoBitrate, int speed, bool alpha,
        nint device) =>
        Create(path, new(width, height, fpsNumerator, fpsDenominator, codec, mode, container,
            rateControl, quality, videoBitrate, speed, alpha), device);

    private static unsafe VideoEncoderHandle Create(string path, EncoderConfig config, nint? device)
    {
        MediaRuntime.EnsureLoaded();
        var session = new VideoEncoderHandle();
        try
        {
            byte* error = stackalloc byte[ERROR_CAPACITY];
            var status = device is { } gpu
                ? NativeMethods.EncoderCreateGpu(in config, path, gpu, out var pointer, error, ERROR_CAPACITY)
                : NativeMethods.EncoderCreate(in config, path, out pointer, error, ERROR_CAPACITY);
            session.SetHandle(pointer);
            if (status != 0)
            {
                var detail = Marshal.PtrToStringUTF8((nint)error) ?? string.Empty;
                throw new InvalidDataException(LanguageCatalog.Format("MediaEncoderInitFailed", detail));
            }
            session.Backend = Marshal.PtrToStringUTF8(NativeMethods.EncoderName(session))!;
            var reason = Marshal.PtrToStringUTF8(NativeMethods.EncoderFallback(session));
            session.FallbackReason = string.IsNullOrEmpty(reason) ? null : reason;
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    /// <summary>Add chapters positioned on the output timeline.</summary>
    public void AddChapter(long startMilliseconds, long endMilliseconds, string title)
    {
        Check(NativeMethods.EncoderChapter(this, startMilliseconds, endMilliseconds, title));
    }

    /// <summary>Consume one frame synchronously. The caller may reuse the pixel buffer on return.</summary>
    public unsafe void Write(ReadOnlySpan<byte> pixels, int stride, long index)
    {
        fixed (byte* bytes = pixels)
        {
            Check(NativeMethods.EncoderPush(this, bytes, (ulong)pixels.Length, stride, index));
        }
    }

    /// <summary>Consume a completed BGRA8 texture on the session device. It may be reused on return.</summary>
    public void WriteGpu(nint texture, long frameIndex)
    {
        Check(NativeMethods.EncoderPushGpu(this, texture, frameIndex));
    }

    /// <summary>Keep the input alive and unchanged until the next GPU write, completion or disposal returns.</summary>
    public void QueueGpu(nint texture, long frameIndex)
    {
        if (SupportsGpuQueue)
        {
            Check(NativeMethods.EncoderQueueGpu(this, texture, frameIndex));
            return;
        }
        // An older native runtime supports only synchronous texture consumption.
        WriteGpu(texture, frameIndex);
    }

    /// <summary>Drain the encoder, attach a compatible audio track if supplied and finalize the temporary output.</summary>
    public void Complete(string path, string? audioPath)
    {
        Check(NativeMethods.EncoderMux(this, path, audioPath));
    }

    /// <summary>Signal cancellation to the encoder and muxer.</summary>
    public void Cancel()
    {
        NativeMethods.EncoderCancel(this);
    }

    /// <summary>Release the native session and open media files.</summary>
    protected override bool ReleaseHandle()
    {
        NativeMethods.EncoderDestroy(handle);
        return true;
    }

    private void Check(int status)
    {
        if (status == CANCELLED)
        {
            throw new OperationCanceledException();
        }
        if (status != 0)
        {
            var error = Marshal.PtrToStringUTF8(NativeMethods.EncoderError(this));
            throw new InvalidDataException(LanguageCatalog.Format("MediaVideoEncodeFailed", Backend, error ?? string.Empty));
        }
    }
}
