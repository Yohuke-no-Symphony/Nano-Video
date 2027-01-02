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
    private bool textures;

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

    /// <summary>Prepare the shared BT.709 to sRGB lookup table without opening a decoder or a GPU device.</summary>
    public static bool PrepareTransfer()
    {
        try
        {
            MediaRuntime.EnsureLoaded();
            return NativeMethods.HasTransferWarmup && NativeMethods.DecodePrepareTransfer() == 0;
        }
        catch (Exception error) when (error is DllNotFoundException or BadImageFormatException or
            EntryPointNotFoundException or PlatformNotSupportedException)
        {
            // An optional warmup must not make an unused video a required dependency.
            return false;
        }
    }

    public bool HasKeyframeBetween(double after, double through) =>
        NativeMethods.HasKeyframeIndex && NativeMethods.DecodeHasKeyframeBetween(this, after, through) != 0;

    /// <summary>Query a successful read before advancing the cursor. Older runtimes do not report timings.</summary>
    public (double SeekMs, double CodecMs, double ConversionMs, double? Keyframe)? LastReadTiming(double target)
    {
        if (NativeMethods.HasReadTiming &&
            NativeMethods.DecodeLastTiming(this, target, out var seek, out var codec, out var conversion, out var keyframe) != 0)
        {
            return (seek / 1e6, codec / 1e6, conversion / 1e6, keyframe < 0 ? null : keyframe);
        }
        return null;
    }

    /// <summary>Open a video stream by absolute path and apply quarter turns with positive angles counterclockwise.</summary>
    public void Open(int stream, int rotation) => Open(stream, rotation, 0);

    /// <summary>Use an MTLDevice or ID3D11Device to convert compatible hardware frames.</summary>
    public void Open(int stream, int rotation, nint device)
    {
        var error = stackalloc byte[CAPACITY];
        var enable = device != 0 && NativeMethods.HasDecodeTexture;
        Check(enable ? NativeMethods.DecodeOpenDevice(this, path, stream, rotation, device, error, CAPACITY)
            : NativeMethods.DecodeOpen(this, path, stream, rotation, error, CAPACITY), error);
        textures = enable;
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
        CancellationToken superseded = default) =>
        ReadWindowCore(bgra, width, height, seek, upperBound, neighbors, out skipped, out end, out hit,
            false, out _, superseded);

    /// <summary>On a texture hit the fallback span is untouched. Dispose the texture after all GPU readers finish.</summary>
    public double? ReadTextureWindow(Span<byte> bgra, int width, int height, double? seek, double upperBound,
        NativeVideoNeighborhood? neighbors, out bool skipped, out double? end, out bool hit,
        out NativeVideoTexture? texture, CancellationToken superseded = default) =>
        ReadWindowCore(bgra, width, height, seek, upperBound, neighbors, out skipped, out end, out hit,
            textures, out texture, superseded);

    private double? ReadWindowCore(Span<byte> bgra, int width, int height, double? seek, double upperBound,
        NativeVideoNeighborhood? neighbors, out bool skipped, out double? end, out bool hit,
        bool tryTexture, out NativeVideoTexture? texture, CancellationToken superseded)
    {
        superseded.ThrowIfCancellationRequested();
        texture = null;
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
            nint output = 0;
            int result, backend, gap;
            double seconds, next;
            var seekFlag = seek.HasValue ? 1 : 0;
            if (tryTexture)
            {
                result = neighbors is { IsInvalid: false, IsClosed: false } && NativeMethods.HasDecodeTextureCache
                    ? NativeMethods.DecodeWindowTextureCached(this, target, seekFlag, epoch, pixels, (uint)bgra.Length,
                        width, height, out seconds, out next, out backend, out gap, message, CAPACITY, out output,
                        neighbors, upperBound, out reused)
                    : NativeMethods.DecodeWindowTexture(this, target, seekFlag, epoch, pixels, (uint)bgra.Length,
                        width, height, out seconds, out next, out backend, out gap, message, CAPACITY, out output);
            }
            else
            {
                result = neighbors is { IsInvalid: false, IsClosed: false }
                    ? NativeMethods.DecodeWindowCached(this, target, seekFlag, epoch, pixels, (uint)bgra.Length,
                        width, height, out seconds, out next, out backend, out gap, message, CAPACITY, neighbors, upperBound, out reused)
                    : NativeMethods.DecodeWindow(this, target, seekFlag, epoch, pixels, (uint)bgra.Length,
                        width, height, out seconds, out next, out backend, out gap, message, CAPACITY);
            }
            if (result == SEEK_SUPERSEDED)
            {
                superseded.ThrowIfCancellationRequested();
            }
            skipped = gap != 0;
            hit = reused != 0;
            end = result == 0 ? next : null;
            var start = FinishRead(result, seconds, backend, message);
            if (output != 0)
            {
                texture = new(output);
            }
            return start;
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
