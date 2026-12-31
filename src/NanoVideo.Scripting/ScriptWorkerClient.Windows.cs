using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

public sealed partial class ScriptWorkerClient
{
    /// <summary>Use a dedicated worker for each window instance and replacement candidate.</summary>
    public async Task<ScriptResult> DrawWindowAsync(EditorWindowRequest request, EditorSnapshot snapshot,
        EditorSelection selection, TimeSpan timeout, bool trusted, CancellationToken token = default,
        Action<ScriptLog>? log = null, AssetReader? assets = null)
    {
        if (!trusted)
        {
            return ScriptResult.Failure("VM2013", LanguageCatalog.Get("PipelineScriptTrust"));
        }
        ScriptArtifact? artifact;
        long version;
        lock (projectGate)
        {
            artifact = project;
            version = revision;
        }
        if (artifact is null || artifact.Build.Diagnostics.Any(issue => issue.IsError) ||
            artifact.Build.Windows.FirstOrDefault(schema => schema.Id == request.Id) is not { } window ||
            request.InstanceId == Guid.Empty || !selection.IsValidFor(snapshot))
        {
            return Invalid();
        }
        var message = new ScriptRequest("", new FrameContext(0, new(1)), 0, Artifact: artifact, ScriptId: window.ScriptId,
            Revision: version, LanguageId: LanguageCatalog.Current, Editor: snapshot, Selection: selection)
        {
            Window = request, Assets = assets
        };
        var result = await SendAsync(message, timeout, token, log).ConfigureAwait(false);
        lock (projectGate)
        {
            if (version != revision || result.Success && (result.Window?.InstanceId != request.InstanceId ||
                result.Window.Widgets is null || result.Changes is { } changes && !changes.IsValidFor(snapshot)))
            {
                return Invalid();
            }
        }
        return result;

        static ScriptResult Invalid() => ScriptResult.Failure("VM2041", LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
    }
}
