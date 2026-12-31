using System.Runtime.InteropServices;

namespace NanoVideo.Media.Interop;

internal static unsafe partial class NativeMethods
{
    private const string WINDOW = "nv_decode_window";
    private const string SEEK_EPOCH = "nv_decode_set_seek_epoch";
    private const string CACHED_WINDOW = "nv_decode_window_cached";
    private static readonly Lazy<bool> hasWindow = new(SupportsWindow);

    internal static bool HasDecodeWindow => hasWindow.Value;
    internal static bool HasDecodeNeighbors => HasDecodeWindow && NativeLibrary.TryGetExport(handle.Value, CACHED_WINDOW, out _);

    private static bool SupportsWindow() =>
        NativeLibrary.TryGetExport(handle.Value, WINDOW, out _) && NativeLibrary.TryGetExport(handle.Value, SEEK_EPOCH, out _);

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

    [LibraryImport(LIBRARY, EntryPoint = WINDOW)]
    internal static partial int DecodeWindow(NativeVideoDecoder session, double targetSeconds, int seek, ulong epoch,
        byte* pixels, uint length, int width, int height, out double seconds, out double endSeconds,
        out int backend, out int skipped, byte* message, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = SEEK_EPOCH)]
    internal static partial void DecodeSetSeekEpoch(NativeVideoDecoder session, ulong epoch);

    [LibraryImport(LIBRARY, EntryPoint = CACHED_WINDOW)]
    internal static partial int DecodeWindowCached(NativeVideoDecoder session, double targetSeconds, int seek, ulong epoch,
        byte* pixels, uint length, int width, int height, out double seconds, out double endSeconds, out int backend,
        out int skipped, byte* message, uint capacity, NativeVideoNeighborhood neighbors, double upperBound, out int hit);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_neighbors_create")]
    internal static partial nint DecodeNeighborsCreate(ulong budget);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_neighbors_usage")]
    internal static partial void DecodeNeighborsUsage(NativeVideoNeighborhood neighbors, out long bytes, out long stored, out long hits);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_neighbors_destroy")]
    internal static partial void DecodeNeighborsDestroy(nint neighbors);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_cancel")]
    internal static partial void DecodeCancel(NativeVideoDecoder session);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_destroy")]
    internal static partial void DecodeDestroy(nint session);
}
