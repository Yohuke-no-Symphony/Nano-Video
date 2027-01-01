namespace NanoVideo.Scripting;

/// <summary>Maps logical P/Invoke names to a unique library from the current project's platform selection.</summary>
public static class NativePluginResolver
{
    public static string? Resolve(string libraryName, IEnumerable<string> paths)
    {
        if (Path.GetFileName(libraryName) != libraryName)
        {
            return null;
        }
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var suffix = OperatingSystem.IsWindows() ? ".dll" : OperatingSystem.IsMacOS() ? ".dylib" : ".so";
        var candidates = paths.ToArray();
        foreach (var name in new[] { libraryName, libraryName + suffix, "lib" + libraryName + suffix, "lib" + libraryName })
        {
            var match = candidates.SingleOrDefault(path => Path.GetFileName(path).Equals(name, comparison));
            if (match is not null)
            {
                return match;
            }
        }
        return null;
    }
}
