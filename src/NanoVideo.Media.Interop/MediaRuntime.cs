using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>Verify the native library and its FFmpeg dependencies before creating media handles.</summary>
public static class MediaRuntime
{
    private const uint ABI_VERSION = 2;
    private static readonly Lazy<uint> version = new(Validate);

    /// <summary>Load the bundled library and reject incompatible ABI versions before calling it.</summary>
    public static void EnsureLoaded() => _ = version.Value;

    private static uint Validate()
    {
        var actual = NativeMethods.AbiVersion();
        if (actual != ABI_VERSION)
        {
            throw new BadImageFormatException(LanguageCatalog.Format("MediaNativeAbiMismatch", actual, ABI_VERSION));
        }
        if (NativeMethods.CheckRuntime() != 0)
        {
            throw new BadImageFormatException(LanguageCatalog.Get("MediaNativeFfmpegMismatch"));
        }
        return actual;
    }
}
