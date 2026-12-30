using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>Native decoding session with caller-owned pixel memory. Only cancellation may overlap a frame read.</summary>
public sealed unsafe class NativeVideoDecoder : SafeHandleZeroOrMinusOneIsInvalid
{
    private const int CAPACITY = 1024;
    private readonly string path;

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
