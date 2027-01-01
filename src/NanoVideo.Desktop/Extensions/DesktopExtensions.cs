using System.Reflection;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Extensions;

/// <summary>One committed generation of project registrations. A candidate is built before replacing the current one.</summary>
internal sealed class DesktopExtensions : IDisposable
{
    private readonly List<IDesktopExtension> entries = [];
    private readonly List<DesktopExtensionRegistry> registries = [];
    private DesktopExtensionLoader? loader;
    private DirectoryInfo? nativeDirectory;

    internal IReadOnlyDictionary<string, Guid> Origins { get; private set; } = new Dictionary<string, Guid>();
    internal IReadOnlyList<Assembly> Assemblies { get; private set; } = [];
    internal IReadOnlyList<DesktopExtensionRegistry> Active => registries;
    internal bool HasInspectors => registries.Any(registry => registry.Inspectors.Count > 0);
    internal bool Handles(InspectorBinding binding) => registries.Any(registry => registry.Handles(binding));

    internal static DesktopExtensions Register(DesktopExtensionLoader loader, DirectoryInfo? nativeDirectory, string[] roots, IReadOnlyDictionary<string, Guid> origins)
    {
        var generation = new DesktopExtensions { loader = loader, nativeDirectory = nativeDirectory, Origins = origins };
        try
        {
            var assemblies = roots.Select(name => loader.LoadFromAssemblyName(new AssemblyName(name))).ToArray();
            generation.Assemblies = assemblies;
            foreach (var assembly in assemblies)
            {
                foreach (var type in assembly.ExportedTypes.Where(t => !t.IsAbstract && !t.ContainsGenericParameters &&
                    typeof(IDesktopExtension).IsAssignableFrom(t)))
                {
                    var tool = (IDesktopExtension)Activator.CreateInstance(type)!;
                    generation.entries.Add(tool);
                    var registry = new DesktopExtensionRegistry(type.FullName!);
                    tool.Register(registry);
                    generation.registries.Add(registry);
                }
            }
            return generation;
        }
        catch
        {
            generation.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        registries.Clear();
        Assemblies = [];
        foreach (var entry in entries.AsEnumerable().Reverse())
        {
            try
            {
                entry.Dispose();
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning(error.Message);
            }
        }
        entries.Clear();
        loader?.Unload();
        loader = null;
        if (nativeDirectory is not null)
        {
            try
            {
                nativeDirectory.Delete(recursive: true);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning(error.Message);
            }
            nativeDirectory = null;
        }
    }
}
