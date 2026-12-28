using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>系统音频输出。写入和查询均以 48 kHz 双声道 PCM 采样帧计量。</summary>
public sealed unsafe class NativeAudioOutput : SafeHandleZeroOrMinusOneIsInvalid
{
    private const int CAPACITY = 1024;

    public NativeAudioOutput() : base(true)
    {
        MediaRuntime.EnsureLoaded();
        var error = stackalloc byte[CAPACITY];
        Check(NativeMethods.AudioOutputCreate(out var session, 48000, 2, error, CAPACITY), error);
        SetHandle(session);
    }

    /// <summary>查询设备实际消费的媒体帧与队列中尚未播放的帧数。</summary>
    public (long Played, int Queued) ReadClock()
    {
        var error = stackalloc byte[CAPACITY];
        Check(NativeMethods.AudioOutputClock(this, out var played, out var queued, error, CAPACITY), error);
        return (played, queued);
    }

    /// <summary>提交交错的双声道采样块。</summary>
    public void Write(ReadOnlySpan<float> stereo)
    {
        if (stereo.Length % 2 != 0)
        {
            throw new ArgumentException(LanguageCatalog.Get("MediaUnpairedChannel"), nameof(stereo));
        }
        var error = stackalloc byte[CAPACITY];
        fixed (float* samples = stereo)
        {
            Check(NativeMethods.AudioOutputWrite(this, samples, stereo.Length / 2, error, CAPACITY), error);
        }
    }

    /// <summary>暂停或开始系统音频输出。</summary>
    public void Pause(bool paused)
    {
        var error = stackalloc byte[CAPACITY];
        Check(NativeMethods.AudioOutputPause(this, paused ? 1 : 0, error, CAPACITY), error);
    }

    protected override bool ReleaseHandle()
    {
        NativeMethods.AudioOutputDestroy(handle);
        return true;
    }

    private static void Check(int result, byte* error)
    {
        if (result != 0)
        {
            var detail = Marshal.PtrToStringUTF8((nint)error) ?? string.Empty;
            throw new IOException(LanguageCatalog.Format("MediaAudioOutputFailed", detail));
        }
    }
}
