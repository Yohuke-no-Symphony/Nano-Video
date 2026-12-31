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

    /// <summary>Freeze sources when queueing a job. The version store retains only design data and can neither store nor inherit script trust.</summary>
    public static async Task<VersionSnapshot> FreezeAsync(ProjectFile project, bool trusted, string? versionId = null,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        CheckTrust(project.Document);
        if (versionId is null)
        {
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
            var scripts = snapshot.File.Document.Scripts.Where(script => !script.IsEditorOnly).ToArray();
            if (scripts.Any(script => script.Kind != "Shader"))
            {
                var compiled = await Task.Run(() => ProjectScripts.Compile(scripts, token), token).ConfigureAwait(false);
                if (!compiled.Success)
                {
                    throw new InvalidDataException(compiled.Message);
                }
            }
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
