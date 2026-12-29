using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Scripting;

namespace NanoVideo.Pipeline;

internal static class VersionExport
{
    /// <summary>在任务入队时冻结来源。版本库只保存设计数据，不能保存或继承脚本信任。</summary>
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
                throw new InvalidOperationException(LanguageCatalog.Format("VersionConflict",
                    string.Join(", ", output.Conflicts.Select(update => update.Current.Name))));
            }
            project = project with { Document = output.Document };
        }
        var store = new ProjectVersions(project);
        var snapshot = await (versionId is null ? store.FreezeAsync(token) : store.OpenAsync(versionId, token))
            .ConfigureAwait(false);
        try
        {
            token.ThrowIfCancellationRequested();
            if (versionId is not null && snapshot.File.Document.TimelineId != project.Document.TimelineId)
            {
                throw new InvalidDataException(LanguageCatalog.Format("VersionWrongTimeline", versionId));
            }
            CheckTrust(snapshot.File.Document);
            var scripts = snapshot.File.Document.Scripts;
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
