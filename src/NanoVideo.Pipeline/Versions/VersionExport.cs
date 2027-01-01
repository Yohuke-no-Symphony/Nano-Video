using System.Diagnostics;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Localization;
using NanoVideo.Rendering;
using NanoVideo.Scripting;

namespace NanoVideo.Pipeline;

internal static class VersionExport
{
    internal static Task<VersionSnapshot> FreezeDesignAsync(ProjectFile project, CancellationToken token)
    {
        return new ProjectVersions(project).FreezeAsync(ActiveTextures, token);

        IEnumerable<Guid> ActiveTextures(MaterialAsset material, MaterialInstance[] instances)
        {
            var document = project.Document;
            var graph = material.Passes.Length == 0
                ? document.Graphs.FirstOrDefault(g => g.Id == material.ShaderId && g.Kind == GraphKind.Shader)
                : null;
            if (material.Textures.Count == 0 && instances.All(i => i.Textures.Count == 0) &&
                graph?.Graph.Nodes.Any(n => n.AssetId.HasValue) != true)
            {
                yield break;
            }
            token.ThrowIfCancellationRequested();
            string Source(Guid id)
            {
                var shader = document.Scripts.FirstOrDefault(s => s.Id == id && s.Kind == "Shader" && !s.Missing)
                    ?? throw new InvalidDataException($".hlsl: {id}");
                return ShaderIncludes.Expand(document.Resources, shader.Path ?? "", shader.Source);
            }
            var generated = graph is null ? null : ShaderGraphs.Compile(graph, Source, document.Graphs);
            using var program = generated is null ? new MaterialProgram(material, Source) :
                new MaterialProgram(generated.Bind(material), id => generated.Sources[id]);
            foreach (var instance in instances)
            {
                foreach (var texture in program.TextureBindings(instance))
                {
                    yield return texture.Value;
                }
            }
        }
    }

    private static async Task<ProjectFile> RefreshOutputsAsync(ProjectFile project, bool trusted, CancellationToken token)
    {
        var document = project.Document;
        var editor = trusted && document.Scripts.Any(s => s.IsEditorOnly || s.Kind != "Shader" &&
            document.Resources.Any(r => r.Extension == ".asmdef"));
        var midi = document.Assets.Any(a => a.Origin is null && a.Kind == AssetKind.Midi &&
            !a.Path.EndsWith(".nvasset", StringComparison.OrdinalIgnoreCase));
        if (!editor && !midi)
        {
            return project;
        }
        var build = editor ? await Task.Run(() => ProjectScripts.CompileProject(document.Scripts, document.Resources,
            item => File.ReadAllBytes(AssetDisk.Resolve(project.DirectoryPath, item.Path)), false, token,
            project.CacheProjectDirectory), token)
            .ConfigureAwait(false) : null;
        if (!midi && build?.Importers.Count is not > 0)
        {
            return project;
        }
        var imports = await ProjectImports.PrepareAsync(project, build, trusted, token, warmMedia: false).ConfigureAwait(false);
        if (imports.Errors.Count > 0)
        {
            var active = new ProjectVersions(project).ActiveDocument(token);
            if (active.Assets.Any(a => a.Origin is { } origin && imports.FailedSources.Contains(origin.ParentId)) ||
                active.Resources.Any(r => r.Origin is { } origin && imports.FailedSources.Contains(origin.ParentId)))
            {
                throw new InvalidDataException(string.Join("\n", imports.Errors));
            }
        }
        return project with { Document = imports.Apply(document) };
    }

    /// <summary>Freeze sources when queueing a job. The version store retains only design data and can neither store nor inherit script trust.</summary>
    public static async Task<VersionSnapshot> FreezeAsync(ProjectFile project, bool trusted, string? versionId = null,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var started = Stopwatch.GetTimestamp();
        CheckTrust(project.Document);
        if (versionId is null)
        {
            // Only rebuild current sources. Historical snapshots already contain their selected outputs.
            project = await RefreshOutputsAsync(project, trusted, token).ConfigureAwait(false);
            var output = await CompositionVariants.RefreshOutputAsync(project, token).ConfigureAwait(false);
            output.ThrowIfFailed();
            if (output.Conflicts.Length > 0)
            {
                throw new OutputConflictException(output.Conflicts);
            }
            project = project with { Document = output.Document };
        }
        var snapshot = await (versionId is null ? FreezeDesignAsync(project, token) :
                new ProjectVersions(project).OpenAsync(versionId, token))
            .ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (versionId is not null && snapshot.File.Document.TimelineId != project.Document.TimelineId)
            {
                throw new InvalidDataException(LanguageCatalog.Format("VersionWrongTimeline", versionId));
            }
            CheckTrust(snapshot.File.Document);
            bool? fromCache = null;
            var scripts = snapshot.File.Document.Scripts.Where(script => !script.IsEditorOnly).ToArray();
            if (scripts.Any(script => script.Kind != "Shader"))
            {
                var compiled = await Task.Run(() => ProjectScripts.CompileProject(scripts,
                    snapshot.File.Document.Resources,
                    resource => File.ReadAllBytes(AssetDisk.Resolve(snapshot.File.DirectoryPath, resource.Path)), true, token,
                    snapshot.File.CacheProjectDirectory),
                    token).ConfigureAwait(false);
                fromCache = compiled.FromCache;
                if (!compiled.Success)
                {
                    throw new InvalidDataException(compiled.Message);
                }
            }
            snapshot.RecordPreparation(started, fromCache);
            return snapshot;
        }
        catch
        {
            snapshot.Dispose();
            throw;
        }

        void CheckTrust(ProjectDocument document)
        {
            if (!trusted && ScriptSources.Enumerate(document).Any())
            {
                throw new InvalidOperationException(LanguageCatalog.Get("PipelineScriptTrust"));
            }
        }
    }
}
