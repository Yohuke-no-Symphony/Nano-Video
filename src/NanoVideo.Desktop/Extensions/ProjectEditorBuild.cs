using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Extensions;

/// <summary>All compilation and discovery operate on one snapshot. Only Register runs on the UI thread.</summary>
internal sealed class ProjectEditorBuild
{
    private readonly Dictionary<string, ReadOnlyMemory<byte>> images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Guid> origins = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> roots = [];
    private readonly List<(Guid Id, string Name, byte[] Image)> native = [];

    internal static ProjectEditorBuild Prepare(ProjectFile project, ScriptVersion? version, CancellationToken token)
    {
        var result = new ProjectEditorBuild();
        var document = project.Document;
        var groups = ScriptAssemblyPlan.Create(document.Scripts, document.Resources);
        var plugins = document.Resources.Where(PluginLibraries.Matches).ToArray();
        var inputs = new Dictionary<Guid, string>();
        var sourceGroups = groups.Select(group => group.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var resource in plugins.Where(PluginLibraries.IsManaged))
        {
            token.ThrowIfCancellationRequested();
            var image = Read(resource);
            var name = result.AddImage(image, resource.Id, resource.Path);
            inputs.Add(resource.Id, name);
        }
        if (version is not null)
        {
            foreach (var (id, image) in version.EditorBuild.AssemblyImages.Where(item => sourceGroups.Contains(item.Name)))
            {
                if (image.Length == 0)
                {
                    throw new InvalidDataException(id);
                }
                result.AddImage(image, null, id);
            }
        }
        foreach (var group in groups.Where(g => g.EnableAvalonia))
        {
            token.ThrowIfCancellationRequested();
            var dependencies = group.References.Concat(group.Libraries.Select(resource => inputs[resource.Id]));
            var markup = group.AvaloniaResources.Where(ProjectEditorCompiler.IsView).ToArray();
            var image = ProjectEditorCompiler.Compile(group, result.images, dependencies, markup, token);
            result.AddImage(image, null, group.Name);
        }
        if (result.roots.Count > 0)
        {
            foreach (var resource in ScriptAssemblyPlan.NativeLibraries(plugins, false))
            {
                token.ThrowIfCancellationRequested();
                result.native.Add((resource.Id, resource.Name, Read(resource)));
            }
        }
        return result;

        byte[] Read(ProjectResource resource) => version?.LibraryImages.TryGetValue(resource.Id, out var bytes) == true
            ? bytes : File.ReadAllBytes(AssetDisk.Resolve(project.DirectoryPath, resource.Path));
    }

    // Discover entry points by metadata before loading anything, including when no .cs file references the DLL.
    private string AddImage(ReadOnlyMemory<byte> image, Guid? origin, string source)
    {
        using var pe = new PEReader(new MemoryStream(image.ToArray(), writable: false));
        if (!pe.HasMetadata || !pe.GetMetadataReader().IsAssembly)
        {
            throw new InvalidDataException(source);
        }
        var reader = pe.GetMetadataReader();
        var name = reader.GetString(reader.GetAssemblyDefinition().Name);
        if (!images.TryAdd(name, image))
        {
            throw new InvalidDataException($"{source} · {name}");
        }
        if (origin.HasValue)
        {
            origins.Add(name, origin.Value);
        }
        foreach (var handle in reader.TypeReferences)
        {
            var reference = reader.GetTypeReference(handle);
            var type = reader.GetString(reference.Name);
            if (type is nameof(IDesktopExtension) or nameof(ProjectSettingsAttribute) or nameof(PreferencesAttribute) or nameof(SettingsEditorAttribute))
            {
                roots.Add(name);
                break;
            }
        }
        return name;
    }

    internal DesktopExtensions Activate(Action<Guid, string> running)
    {
        if (roots.Count == 0)
        {
            return new();
        }
        var folder = native.Count == 0 ? null : Directory.CreateTempSubdirectory("nv-editor-native-");
        try
        {
            var paths = native.ToDictionary(entry => entry.Name, entry =>
                ProjectNativeLibrary.Stage(folder!.FullName, entry.Name, entry.Id, entry.Image, running));
            var loader = new DesktopExtensionLoader(images, paths);
            return DesktopExtensions.Register(loader, folder, [.. roots], origins);
        }
        catch
        {
            if (folder?.Exists == true)
            {
                folder.Delete(recursive: true);
            }
            throw;
        }
    }
}
