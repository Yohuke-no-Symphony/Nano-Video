using System.Runtime.InteropServices;

namespace NanoVideo.Core.Projects;

/// <summary>Resolves imported plug-ins for the process that will actually load them.</summary>
public static class PluginLibraries
{
    public static string HostSystem => OperatingSystem.IsMacOS() ? "macOS" :
        OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : "Unknown";

    public static string HostCpu => RuntimeInformation.ProcessArchitecture.ToString();

    public static bool IsPlugin(ProjectResource resource) => IsExtension(resource.Extension);

    public static bool IsExtension(string extension) => extension is ".dll" or ".dylib" or ".so";

    public static bool IsManaged(ProjectResource resource) =>
        resource.Extension == ".dll" && resource.Plugin?.Managed != false;

    public static bool IsNative(ProjectResource resource) => IsPlugin(resource) && !IsManaged(resource);

    public static bool Matches(ProjectResource resource) => Matches(resource, HostSystem, HostCpu);

    public static bool Matches(ProjectResource resource, string system, string cpu)
    {
        if (!IsPlugin(resource) || resource.Missing)
        {
            return false;
        }
        if (resource.Plugin is not { } settings)
        {
            return resource.Extension switch
            {
                ".dylib" => system == "macOS",
                ".so" => system == "Linux",
                _ => true
            };
        }
        return (settings.OperatingSystem == "Any" || settings.OperatingSystem == system) &&
            (settings.Cpu == "Any" || settings.Cpu == cpu) &&
            (settings.BinarySystem == "Any" || settings.BinarySystem == system) &&
            (settings.BinaryCpu == "Any" || settings.BinaryCpu?.Split(',').Contains(cpu) == true);
    }
}
