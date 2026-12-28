using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>将文件中首条音频流解码为交错存储的单声道或立体声浮点 PCM。</summary>
public sealed unsafe class NativeAudioDecoder : SafeHandleZeroOrMinusOneIsInvalid
{
    private const int CAPACITY = 1024;
    private readonly string path;
    private readonly int channels;

    public NativeAudioDecoder(string path, bool stereo) : base(true)
    {
        this.path = Path.GetFullPath(path);
        channels = stereo ? 2 : 1;
        MediaRuntime.EnsureLoaded();
        var error = stackalloc byte[CAPACITY];
        Check(NativeMethods.AudioDecoderCreate(out var session, error, CAPACITY), error);
        SetHandle(session);
    }

    /// <summary>以指定输出采样率打开音频并按输出采样帧定位。</summary>
    public void Open(int rate, long first = 0)
    {
        var error = stackalloc byte[CAPACITY];
        Check(NativeMethods.AudioDecoderOpen(this, path, -1, rate, channels, error, CAPACITY), error);
        if (first > 0)
        {
            Check(NativeMethods.AudioDecoderSeek(this, first, error, CAPACITY), error);
        }
    }

    /// <summary>返回写入的浮点样本数，零表示已完整刷新重采样缓冲。</summary>
    public int Read(Span<float> samples)
    {
        var error = stackalloc byte[CAPACITY];
        fixed (float* buffer = samples)
        {
            var result = NativeMethods.AudioDecoderRead(this, buffer, samples.Length / channels,
                out var frames, out _, error, CAPACITY);
            if (result == 1)
            {
                return 0;
            }
            Check(result, error);
            return checked(frames * channels);
        }
    }

    /// <summary>取消正在执行的打开、定位或解码操作。</summary>
    public void Cancel() => NativeMethods.AudioDecoderCancel(this);

    protected override bool ReleaseHandle()
    {
        NativeMethods.AudioDecoderDestroy(handle);
        return true;
    }

    private void Check(int result, byte* error)
    {
        if (result == 6)
        {
            throw new OperationCanceledException();
        }
        if (result != 0)
        {
            var detail = Marshal.PtrToStringUTF8((nint)error) ?? string.Empty;
            throw new InvalidDataException(LanguageCatalog.Format("MediaAudioDecodeFailed", path, detail));
        }
    }
}
