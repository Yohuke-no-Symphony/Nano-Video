using System.Runtime.InteropServices;

namespace NanoVideo.Media.Interop;

internal static unsafe partial class NativeMethods
{
    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_decoder_create")]
    internal static partial int AudioDecoderCreate(out nint session, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_decoder_open", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int AudioDecoderOpen(NativeAudioDecoder session, string path, int stream,
        int rate, int channels, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_decoder_read")]
    internal static partial int AudioDecoderRead(NativeAudioDecoder session, float* samples, int frames,
        out int length, out long start, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_decoder_seek")]
    internal static partial int AudioDecoderSeek(NativeAudioDecoder session, long sample, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_decoder_cancel")]
    internal static partial void AudioDecoderCancel(NativeAudioDecoder session);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_decoder_destroy")]
    internal static partial void AudioDecoderDestroy(nint session);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_output_create")]
    internal static partial int AudioOutputCreate(out nint session, int rate, int channels, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_output_write")]
    internal static partial int AudioOutputWrite(NativeAudioOutput session, float* samples, int frames,
        byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_output_clock")]
    internal static partial int AudioOutputClock(NativeAudioOutput session, out long played, out int queued,
        byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_output_pause")]
    internal static partial int AudioOutputPause(NativeAudioOutput session, int paused, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_output_set_gain")]
    internal static partial int AudioOutputSetGain(NativeAudioOutput session, float gain, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_output_get_gain")]
    internal static partial int AudioOutputGetGain(NativeAudioOutput session, out float gain, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_audio_output_destroy")]
    internal static partial void AudioOutputDestroy(nint session);
}
