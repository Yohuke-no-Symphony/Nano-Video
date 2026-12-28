using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

/// <summary>在创建媒体句柄前验证本机库及其 FFmpeg 依赖。</summary>
public static class MediaRuntime
{
    private const uint ABI_VERSION = 1;
    private static readonly Lazy<uint> version = new(Validate);

    /// <summary>加载应用随附的动态库并验证 ABI，版本不兼容时拒绝调用。</summary>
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
