using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>System audio output. Writes and queries use 48 kHz stereo sample frames.</summary>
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

    public float Gain
    {
        get
        {
            var error = stackalloc byte[CAPACITY];
            Check(NativeMethods.AudioOutputGetGain(this, out var gain, error, CAPACITY), error);
            return gain;
        }
        set
        {
            var error = stackalloc byte[CAPACITY];
            Check(NativeMethods.AudioOutputSetGain(this, value, error, CAPACITY), error);
        }
    }

    /// <summary>Query the frame counts already consumed by the device and still queued.</summary>
    public (long Played, int Queued) ReadClock()
    {
        var error = stackalloc byte[CAPACITY];
        Check(NativeMethods.AudioOutputClock(this, out var played, out var queued, error, CAPACITY), error);
        return (played, queued);
    }

    /// <summary>Submit a block of interleaved stereo samples.</summary>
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

    /// <summary>Pause or start system audio output.</summary>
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
