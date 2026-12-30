using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>原生解码会话。仅取消可与读帧并发，像素内存由调用方持有。</summary>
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

    /// <summary>打开绝对路径指定的视频流，以逆时针为正方向应用直角旋转。</summary>
    public void Open(int stream, int rotation)
    {
        var error = stackalloc byte[CAPACITY];
        Check(NativeMethods.DecodeOpen(this, path, stream, rotation, error, CAPACITY), error);
    }

    /// <summary>顺序读取或跳转至显示区间覆盖目标时刻的帧。流结束时返回空值。</summary>
    public double? Read(Span<byte> bgra, int width, int height, double? seek) =>
        ReadCore(bgra, width, height, seek ?? -1, false, out _);

    /// <summary>连续解码并跳过目标前的中间帧。若下一帧已晚于目标，返回该相邻帧，目标仍由上一帧覆盖。</summary>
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

    /// <summary>打断会话内正在执行的输入输出，后续读取需重新创建会话。</summary>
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
