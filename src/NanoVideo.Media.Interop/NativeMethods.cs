using System.Reflection;
using System.Runtime.InteropServices;

namespace NanoVideo.Media.Interop;

internal static partial class NativeMethods
{
    internal const string LIBRARY = "nanovideo_media";

    static NativeMethods()
    {
        NativeLibrary.SetDllImportResolver(typeof(NativeMethods).Assembly, Resolve);
    }

    private static nint Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != LIBRARY)
        {
            return 0;
        }
        var library = OperatingSystem.IsMacOS() ? "libnanovideo_media.dylib" :
            OperatingSystem.IsWindows() ? "nanovideo_media.dll" : throw new PlatformNotSupportedException();
        var path = Path.Combine(AppContext.BaseDirectory, library);
        if (!File.Exists(path))
        {
            throw new DllNotFoundException($"找不到 {path}，请先运行 build-native.ps1 并重新构建。");
        }
        return NativeLibrary.Load(path, assembly, DllImportSearchPath.UseDllDirectoryForDependencies |
            DllImportSearchPath.System32);
    }

    [LibraryImport(LIBRARY, EntryPoint = "nv_media_abi_version")]
    internal static partial uint AbiVersion();

    [LibraryImport(LIBRARY, EntryPoint = "nv_media_check_runtime")]
    internal static partial int CheckRuntime();
}
