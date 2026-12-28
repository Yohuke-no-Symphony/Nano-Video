using System.Reflection;
using System.Runtime.InteropServices;
using NanoVideo.Localization;

namespace NanoVideo.Media.Interop;

internal static partial class NativeMethods
{
    internal const string LIBRARY = "nanovideo_media";
    private static readonly Lazy<nint> handle = new(LoadLibrary);

    static NativeMethods()
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeMethods).Assembly, Resolve);
    }

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath) =>
        name == LIBRARY ? handle.Value : 0;

    private static nint LoadLibrary()
    {
        var library = OperatingSystem.IsMacOS() ? "libnanovideo_media.dylib" :
            OperatingSystem.IsWindows() ? "nanovideo_media.dll" : throw new PlatformNotSupportedException();
        var path = Path.Combine(AppContext.BaseDirectory, library);
        if (!File.Exists(path))
        {
            throw new DllNotFoundException(LanguageCatalog.Format("MediaNativeLibraryMissing", path));
        }
        return NativeLibrary.Load(path, typeof(NativeMethods).Assembly, DllImportSearchPath.UseDllDirectoryForDependencies |
            DllImportSearchPath.System32);
    }

    [LibraryImport(LIBRARY, EntryPoint = "nv_media_abi_version")]
    internal static partial uint AbiVersion();

    [LibraryImport(LIBRARY, EntryPoint = "nv_media_check_runtime")]
    internal static partial int CheckRuntime();
}
