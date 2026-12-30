using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed record LastScriptBuild(ScriptAsset[] Scripts, ProjectResource[] Includes,
    Dictionary<Guid, Dictionary<Guid, string>>? Functions = null)
{
    private static string PathFor(string directory, ProjectFile project) =>
        Path.Combine(directory, "script-versions", WorkspaceFile.Hash(Path.GetFullPath(project.Path)) + ".json");

    internal static void Save(string directory, ProjectFile project, ScriptVersion version)
    {
        try
        {
            JsonFile.Write(PathFor(directory, project), new LastScriptBuild(version.Scripts, version.Includes,
                version.InlineFunctions()));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // An unavailable user cache must not interrupt playback.
        }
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
                    saved.Includes.All(r => r is { Extension: ".hlsli" }))
                {
                    var build = ScriptVersion.Compile(saved.Scripts, resources:
                        [.. saved.Includes, .. project.Document.Resources.Where(r => r.Extension == ".nvmat")],
                        graphs: ScriptVersion.RestoreFunctions(project.Document.Graphs, saved.Functions));
                    return build.Success ? build : null;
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
