using System.Runtime.InteropServices;

namespace NanoVideo.Media.Interop;

internal static unsafe partial class NativeMethods
{
    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_create")]
    internal static partial int DecodeCreate(out nint session, int mode, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_open", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int DecodeOpen(NativeVideoDecoder session, string path, int stream, int rotation,
        byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_read")]
    internal static partial int DecodeRead(NativeVideoDecoder session, double seekSeconds, byte* pixels, uint length,
        int width, int height, out double seconds, out int backend, byte* message, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_forward")]
    internal static partial int DecodeForward(NativeVideoDecoder session, double targetSeconds, byte* pixels, uint length,
        int width, int height, out double seconds, out int backend, out int skipped, byte* message, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_cancel")]
    internal static partial void DecodeCancel(NativeVideoDecoder session);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_destroy")]
    internal static partial void DecodeDestroy(nint session);
}
