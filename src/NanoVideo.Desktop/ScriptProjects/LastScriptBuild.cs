using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed record LastScriptBuild(ScriptAsset[] Scripts, ProjectResource[] Includes,
    Dictionary<Guid, Dictionary<Guid, string>>? Functions = null, ProjectResource[]? AssemblyInputs = null, string? BuildKey = null,
    Dictionary<Guid, string>? Libraries = null)
{
    private static string PathFor(string directory, ProjectFile project) =>
        Path.Combine(directory, "script-versions", WorkspaceFile.Hash(Path.GetFullPath(project.Path)) + ".json");

    internal static void Save(string directory, ProjectFile project, ScriptVersion version)
    {
        try
        {
            var libraries = new Dictionary<Guid, string>();
            foreach (var (id, image) in version.LibraryImages)
            {
                var digest = Convert.ToHexString(SHA256.HashData(image));
                var path = LibraryPath(directory, digest);
                if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(image))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                    var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.WriteAllBytes(temporary, image);
                        File.Move(temporary, path, overwrite: true);
                    }
                    finally
                    {
                        File.Delete(temporary);
                    }
                }
                libraries.Add(id, digest);
            }
            JsonFile.Write(PathFor(directory, project), new LastScriptBuild(version.Scripts, version.Includes,
                version.InlineFunctions(), version.AssemblyInputs, version.Build.CacheKey, libraries));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An unavailable user cache must not interrupt playback.
        }
    }

    private static string LibraryPath(string directory, string digest) =>
        Path.Combine(directory, "script-versions", "libraries", digest + ".dll");

    private byte[] ReadLibrary(string directory, ProjectResource resource)
    {
        if (Libraries?.GetValueOrDefault(resource.Id) is not { Length: 64 } digest || !digest.All(char.IsAsciiHexDigit))
        {
            throw new InvalidDataException(resource.Path);
        }
        var image = File.ReadAllBytes(LibraryPath(directory, digest));
        if (Convert.ToHexString(SHA256.HashData(image)) != digest)
        {
            throw new InvalidDataException(resource.Path);
        }
        return image;
    }

    internal static ScriptVersion? Load(string directory, ProjectFile project)
    {
        try
        {
            var path = PathFor(directory, project);
            if (File.Exists(path))
            {
                var saved = JsonFile.Read<LastScriptBuild>(path);
                var ids = project.Document.Scripts.Select(s => s.Id).ToHashSet();
                if (saved is { Scripts: not null, Includes: not null } &&
                    (saved.Scripts.Length > 0 || saved.Functions is { Count: > 0 }) &&
                    saved.Scripts.All(s => s is not null && ids.Contains(s.Id)) &&
                    saved.Includes.All(r => r is { Extension: ".hlsli" }) &&
                    (saved.AssemblyInputs ?? []).All(r => r is not null && ScriptAssemblyPlan.IsInput(r)))
                {
                    var build = ScriptVersion.Compile(saved.Scripts, resources:
                        [.. saved.Includes, .. saved.AssemblyInputs ?? [], .. project.Document.Resources.Where(r => r.Extension == ".nvmat")],
                        graphs: ScriptVersion.RestoreFunctions(project.Document.Graphs, saved.Functions),
                        projectDirectory: project.DirectoryPath,
                        libraryReader: saved.Libraries is null ? null : resource => saved.ReadLibrary(directory, resource));
                    return build.Success && (saved.AssemblyInputs?.Any(r => r.Extension == ".dll") != true ||
                        saved.BuildKey == build.Build.CacheKey) ? build : null;
                }
            }
        }
        catch (Exception error) when (error is IOException or JsonException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            // Never attempt to load user code or reuse incompatible cached diagnostics.
        }
        return null;
    }
}
