using System.Reflection;
using System.Runtime.Loader;

namespace NanoVideo.Desktop.Extensions;

internal sealed class DesktopExtensionLoader(DesktopExtensionPackage package) : AssemblyLoadContext(isCollectible: true)
{
    internal Assembly LoadMain() => LoadFromStream(new MemoryStream(package.Files[package.Manifest.Assembly], writable: false));

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name?.StartsWith("Avalonia", StringComparison.Ordinal) == true ||
            assemblyName.Name == "nano-video" ||
            (assemblyName.Name?.StartsWith("nv-", StringComparison.Ordinal) == true &&
             Default.Assemblies.Any(assembly => assembly.GetName().Name == assemblyName.Name)) ||
            assemblyName.Name?.StartsWith("NanoVideo.", StringComparison.Ordinal) == true)
        {
            return null;
        }
        return package.Files.TryGetValue(assemblyName.Name + ".dll", out var bytes)
            ? LoadFromStream(new MemoryStream(bytes, writable: false)) : null;
    }
}
