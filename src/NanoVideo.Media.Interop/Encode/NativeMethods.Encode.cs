using System.Runtime.InteropServices;

namespace NanoVideo.Media.Interop;

internal static partial class NativeMethods
{
    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_create", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int EncoderCreate(in EncoderConfig config, string path, out nint encoder,
        byte* error, int capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_create_gpu", StringMarshalling = StringMarshalling.Utf8)]
    internal static unsafe partial int EncoderCreateGpu(in EncoderConfig config, string path, nint device,
        out nint encoder, byte* error, int capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_name")]
    internal static partial nint EncoderName(VideoEncoderHandle encoder);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_fallback")]
    internal static partial nint EncoderFallback(VideoEncoderHandle encoder);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_error")]
    internal static partial nint EncoderError(VideoEncoderHandle encoder);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_chapter", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int EncoderChapter(VideoEncoderHandle encoder, long start, long end, string title);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_push")]
    internal static unsafe partial int EncoderPush(VideoEncoderHandle encoder, byte* bytes, ulong length, int stride, long index);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_push_gpu")]
    internal static partial int EncoderPushGpu(VideoEncoderHandle encoder, nint texture, long index);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_mux", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int EncoderMux(VideoEncoderHandle encoder, string path, string? audioPath);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_cancel")]
    internal static partial void EncoderCancel(VideoEncoderHandle encoder);

    [LibraryImport(LIBRARY, EntryPoint = "nv_encoder_destroy")]
    internal static partial void EncoderDestroy(nint encoder);
}
