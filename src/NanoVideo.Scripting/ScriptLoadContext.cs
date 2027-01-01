using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>Loads a worker's exact native dependency set together so sibling library references stay local.</summary>
internal sealed class ScriptLoadContext(ScriptModule[] libraries) : AssemblyLoadContext(null, isCollectible: true)
{
    private readonly Lazy<string[]> paths = new(() => Materialize(libraries));

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        if (libraries.Length == 0 || NativePluginResolver.Resolve(unmanagedDllName, paths.Value) is not { } path)
        {
            return 0;
        }
        return LoadUnmanagedDllFromPath(path);
    }

    private static string[] Materialize(ScriptModule[] libraries)
    {
        // Windows pins a loaded DLL until the last native handle closes. Keep each immutable revision at its own path.
        var identity = string.Join('\n', libraries.Select(module => $"{module.Key}:{module.Name}"));
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        var directory = Path.Combine(UserDataDirectory.Current, "ScriptCache", "Native", digest);
        Directory.CreateDirectory(directory);
        var result = new List<string>();
        foreach (var module in libraries)
        {
            if (Path.GetFileName(module.Name) != module.Name || !PluginLibraries.IsExtension(Path.GetExtension(module.Name).ToLowerInvariant()))
            {
                throw new InvalidDataException(module.Name);
            }
            var path = Path.Combine(directory, module.Name);
            if (!Matches(path, module))
            {
                var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.WriteAllBytes(temporary, module.Image);
                    File.Move(temporary, path, overwrite: true);
                }
                catch (IOException) when (Matches(path, module))
                {
                    // Another worker has already published and loaded the same file.
                }
                finally
                {
                    File.Delete(temporary);
                }
            }
            result.Add(path);
        }
        return result.ToArray();
    }

    private static bool Matches(string path, ScriptModule module)
    {
        if (!File.Exists(path))
        {
            return false;
        }
        using var file = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(file)) == module.Key;
    }
}
