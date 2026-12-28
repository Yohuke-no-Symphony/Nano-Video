using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>有序接收完整 BGRA 帧并封装 MP4。取消操作可由独立线程发起。</summary>
public sealed class VideoEncoderHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    private const int CANCELLED = 4;
    private const int ERROR_CAPACITY = 2048;

    private VideoEncoderHandle() : base(true)
    {
    }

    public string Backend { get; private set; } = "";
    public string? FallbackReason { get; private set; }

    /// <summary>根据目标规格初始化编码器，返回实际后端及可选的回退原因。</summary>
    public static unsafe VideoEncoderHandle Open(string videoPath, int width, int height, int fpsNumerator,
        int fpsDenominator, bool hevc, int mode)
    {
        MediaRuntime.EnsureLoaded();
        var config = new EncoderConfig(width, height, fpsNumerator, fpsDenominator, hevc, mode);
        var session = new VideoEncoderHandle();
        try
        {
            byte* error = stackalloc byte[ERROR_CAPACITY];
            var status = NativeMethods.EncoderCreate(in config, videoPath, out var pointer, error, ERROR_CAPACITY);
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

    /// <summary>加入按输出时间线定位的章节。</summary>
    public void AddChapter(long startMilliseconds, long endMilliseconds, string title)
    {
        Check(NativeMethods.EncoderChapter(this, startMilliseconds, endMilliseconds, title));
    }

    /// <summary>同步消费一帧。返回后调用方可复用像素缓冲。</summary>
    public unsafe void Write(ReadOnlySpan<byte> pixels, int stride, long index)
    {
        fixed (byte* bytes = pixels)
        {
            Check(NativeMethods.EncoderPush(this, bytes, (ulong)pixels.Length, stride, index));
        }
    }

    /// <summary>排空编码队列，附加可选的 AAC 音轨并写出临时成片。</summary>
    public void Complete(string path, string? audioPath)
    {
        Check(NativeMethods.EncoderMux(this, path, audioPath));
    }

    /// <summary>通知编码和封装操作中断。</summary>
    public void Cancel()
    {
        NativeMethods.EncoderCancel(this);
    }

    /// <summary>释放原生会话及打开的媒体文件。</summary>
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
