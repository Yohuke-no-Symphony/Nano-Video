using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>Native decoding session with caller-owned pixel memory. Only cancellation may overlap a frame read.</summary>
public sealed unsafe class NativeVideoDecoder : SafeHandleZeroOrMinusOneIsInvalid
{
    private const int CAPACITY = 1024;
    private const int SEEK_SUPERSEDED = 10;
    private readonly string path;
    private ulong seekEpoch;

    public NativeVideoDecoder(string path, int mode) : base(true)
    {
        this.path = path;
        MediaRuntime.EnsureLoaded();
        var error = stackalloc byte[CAPACITY];
        Check(NativeMethods.DecodeCreate(out var session, mode, error, CAPACITY), error);
        SetHandle(session);
    }

    public string? Backend { get; private set; }
    public string? FallbackReason { get; private set; }

    /// <summary>Open a video stream by absolute path and apply quarter turns with positive angles counterclockwise.</summary>
    public void Open(int stream, int rotation)
    {
        var error = stackalloc byte[CAPACITY];
        Check(NativeMethods.DecodeOpen(this, path, stream, rotation, error, CAPACITY), error);
    }

    /// <summary>Read sequentially or seek to the frame covering the requested time. Return null at end of stream.</summary>
    public double? Read(Span<byte> bgra, int width, int height, double? seek) =>
        ReadCore(bgra, width, height, seek ?? -1, false, out _);

    /// <summary>Decode sequentially past intermediate frames. If the next frame starts after the target, return it as the neighbor while the previous frame still covers the target.</summary>
    public double? ReadForward(Span<byte> bgra, int width, int height, double target, out bool skipped) =>
        ReadCore(bgra, width, height, target, true, out skipped);

    /// <summary>Read a display interval. The end is positive infinity at EOF or null for an older runtime.
    /// A superseded selection must be followed by a seek on this session.</summary>
    public double? ReadWindow(Span<byte> bgra, int width, int height, double? seek, double upperBound,
        NativeVideoNeighborhood? neighbors, out bool skipped, out double? end, out bool hit,
        CancellationToken superseded = default)
    {
        superseded.ThrowIfCancellationRequested();
        hit = false;
        var target = seek ?? upperBound;
        if (!NativeMethods.HasDecodeWindow)
        {
            end = null;
            return ReadCore(bgra, width, height, target, !seek.HasValue, out skipped);
        }
        var epoch = Volatile.Read(ref seekEpoch);
        using var registration = superseded.Register(static state =>
        {
            var decoder = (NativeVideoDecoder)state!;
            NativeMethods.DecodeSetSeekEpoch(decoder, Interlocked.Increment(ref decoder.seekEpoch));
        }, this);
        var message = stackalloc byte[CAPACITY];
        fixed (byte* pixels = bgra)
        {
            var reused = 0;
            var result = neighbors is { IsInvalid: false, IsClosed: false }
                ? NativeMethods.DecodeWindowCached(this, target, seek.HasValue ? 1 : 0, epoch, pixels, (uint)bgra.Length,
                    width, height, out var seconds, out var next, out var backend, out var gap, message, CAPACITY,
                    neighbors, upperBound, out reused)
                : NativeMethods.DecodeWindow(this, target, seek.HasValue ? 1 : 0, epoch, pixels, (uint)bgra.Length,
                    width, height, out seconds, out next, out backend, out gap, message, CAPACITY);
            if (result == SEEK_SUPERSEDED)
            {
                superseded.ThrowIfCancellationRequested();
            }
            skipped = gap != 0;
            hit = reused != 0;
            end = result == 0 ? next : null;
            return FinishRead(result, seconds, backend, message);
        }
    }

    private double? ReadCore(Span<byte> bgra, int width, int height, double target, bool forward, out bool skipped)
    {
        var message = stackalloc byte[CAPACITY];
        fixed (byte* pixels = bgra)
        {
            var gap = 0;
            var result = forward
                ? NativeMethods.DecodeForward(this, target, pixels, (uint)bgra.Length, width, height,
                    out var seconds, out var backend, out gap, message, CAPACITY)
                : NativeMethods.DecodeRead(this, target, pixels, (uint)bgra.Length, width, height,
                    out seconds, out backend, message, CAPACITY);
            skipped = gap != 0;
            return FinishRead(result, seconds, backend, message);
        }
    }

    private double? FinishRead(int result, double seconds, int backend, byte* message)
    {
        if (result == 1)
        {
            return null;
        }
        Check(result, message);
        Backend ??= backend switch
        {
            0 => "CPU",
            1 => "VideoToolbox",
            2 => "D3D11VA",
            3 => "Vulkan",
            _ => throw new InvalidDataException(LanguageCatalog.Get("MediaUnknownDecoder"))
        };
        if (*message != 0)
        {
            FallbackReason ??= Marshal.PtrToStringUTF8((nint)message);
        }
        return seconds;
    }

    /// <summary>Interrupt pending I/O. Create a new session before further reads.</summary>
    public void Cancel() => NativeMethods.DecodeCancel(this);

    protected override bool ReleaseHandle()
    {
        NativeMethods.DecodeDestroy(handle);
        return true;
    }

    private void Check(int result, byte* message)
    {
        if (result == 6)
        {
            throw new OperationCanceledException();
        }
        if (result != 0)
        {
            var detail = Marshal.PtrToStringUTF8((nint)message) ?? string.Empty;
            throw new InvalidDataException(LanguageCatalog.Format("MediaVideoDecodeFailed", path, detail));
        }
    }
}
