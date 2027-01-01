using System.Reflection;
using System.Runtime.Loader;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Extensions;

internal sealed class DesktopExtensionLoader(IReadOnlyDictionary<string, ReadOnlyMemory<byte>> images,
    IReadOnlyDictionary<string, ProjectNativeLibrary> native) : AssemblyLoadContext(isCollectible: true)
{
    // Identity is shared only for host contracts. Project code and its private dependencies belong to this revision.
    protected override Assembly? Load(AssemblyName name)
    {
        if (name.Name is not { } id || id is "nano-video" or "nv-core" or "nv-scripting" or "nv-builtins" ||
            id.StartsWith("System.", StringComparison.Ordinal) || id.StartsWith("Avalonia.", StringComparison.Ordinal) ||
            id is "Avalonia" or "CommunityToolkit.Mvvm")
        {
            return null;
        }
        return images.TryGetValue(id, out var image)
            ? LoadFromStream(new MemoryStream(image.ToArray(), writable: false)) : null;
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        if (NativePluginResolver.Resolve(unmanagedDllName, native.Keys) is not { } name)
        {
            return 0;
        }
        var library = native[name];
        var handle = LoadUnmanagedDllFromPath(library.Path);
        library.MarkLoaded();
        return handle;
    }
}
