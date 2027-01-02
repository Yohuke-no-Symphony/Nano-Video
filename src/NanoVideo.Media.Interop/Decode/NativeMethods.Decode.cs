using System.Runtime.InteropServices;

namespace NanoVideo.Media.Interop;

internal static unsafe partial class NativeMethods
{
    private const string WINDOW = "nv_decode_window";
    private const string SEEK_EPOCH = "nv_decode_set_seek_epoch";
    private const string CACHED_WINDOW = "nv_decode_window_cached";
    private const string DEVICE = "nv_decode_open_device";
    private const string TEXTURE = "nv_decode_window_texture";
    private const string CACHED_TEXTURE = "nv_decode_window_texture_cached";
    private const string RELEASE = "nv_decode_texture_release";
    private const string KEYFRAME = "nv_decode_has_keyframe_between";
    private const string READ_TIMING = "nv_decode_last_timing";
    private const string TRANSFER = "nv_decode_prepare_transfer";
    private static readonly Lazy<bool> hasKeyframeIndex = new(SupportsKeyframeIndex);
    private static readonly Lazy<bool> hasReadTiming = new(SupportsReadTiming);
    private static readonly Lazy<bool> hasWindow = new(SupportsWindow);
    private static readonly Lazy<bool> hasTextureCache = new(SupportsTextureCache);

    internal static bool HasDecodeWindow => hasWindow.Value;
    internal static bool HasKeyframeIndex => hasKeyframeIndex.Value;
    internal static bool HasReadTiming => hasReadTiming.Value;
    internal static bool HasTransferWarmup => NativeLibrary.TryGetExport(handle.Value, TRANSFER, out _);
    internal static bool HasDecodeTextureCache => hasTextureCache.Value;
    internal static bool HasDecodeNeighbors => HasDecodeWindow && NativeLibrary.TryGetExport(handle.Value, CACHED_WINDOW, out _);
    internal static bool HasDecodeTexture => HasDecodeWindow && NativeLibrary.TryGetExport(handle.Value, DEVICE, out _) &&
        NativeLibrary.TryGetExport(handle.Value, TEXTURE, out _) && NativeLibrary.TryGetExport(handle.Value, RELEASE, out _);

    private static bool SupportsWindow() =>
        NativeLibrary.TryGetExport(handle.Value, WINDOW, out _) && NativeLibrary.TryGetExport(handle.Value, SEEK_EPOCH, out _);

    private static bool SupportsTextureCache() => NativeLibrary.TryGetExport(handle.Value, CACHED_TEXTURE, out _);

    private static bool SupportsKeyframeIndex() => NativeLibrary.TryGetExport(handle.Value, KEYFRAME, out _);

    private static bool SupportsReadTiming() => NativeLibrary.TryGetExport(handle.Value, READ_TIMING, out _);

    [LibraryImport(LIBRARY, EntryPoint = TRANSFER)]
    internal static partial int DecodePrepareTransfer();

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_create")]
    internal static partial int DecodeCreate(out nint session, int mode, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = "nv_decode_open", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int DecodeOpen(NativeVideoDecoder session, string path, int stream, int rotation,
        byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = DEVICE, StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int DecodeOpenDevice(NativeVideoDecoder session, string path, int stream, int rotation,
        nint device, byte* error, uint capacity);

    [LibraryImport(LIBRARY, EntryPoint = TEXTURE)]
    internal static partial int DecodeWindowTexture(NativeVideoDecoder session, double targetSeconds, int seek, ulong epoch,
        byte* pixels, uint length, int width, int height, out double seconds, out double endSeconds,
        out int backend, out int skipped, byte* message, uint capacity, out nint texture);

    [LibraryImport(LIBRARY, EntryPoint = CACHED_TEXTURE)]
    internal static partial int DecodeWindowTextureCached(NativeVideoDecoder session, double targetSeconds, int seek, ulong epoch,
        byte* pixels, uint length, int width, int height, out double seconds, out double endSeconds,
        out int backend, out int skipped, byte* message, uint capacity, out nint texture,
        NativeVideoNeighborhood neighbors, double upperBound, out int hit);

    [LibraryImport(LIBRARY, EntryPoint = RELEASE)]
    internal static partial void DecodeTextureRelease(nint texture);

    [LibraryImport(LIBRARY, EntryPoint = KEYFRAME)]
    internal static partial int DecodeHasKeyframeBetween(NativeVideoDecoder session, double after, double through);

    [LibraryImport(LIBRARY, EntryPoint = READ_TIMING)]
    internal static partial int DecodeLastTiming(NativeVideoDecoder session, double target, out ulong seekNs,
        out ulong codecNs, out ulong conversionNs, out double keyframe);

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
