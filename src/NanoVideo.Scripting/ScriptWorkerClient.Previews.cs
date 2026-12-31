using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

public sealed partial class ScriptWorkerClient
{
    /// <summary>Evaluates one read-only preview frame. Use a dedicated worker for each visible instance.</summary>
    public async Task<ScriptResult> DrawPreviewAsync(InspectorPreviewRequest request, AssetReader assets,
        TimeSpan timeout, bool trusted, CancellationToken token = default, Action<ScriptLog>? log = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        token.ThrowIfCancellationRequested();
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
        if (!request.Valid || artifact is null || artifact.Build.Diagnostics.Any(item => item.IsError) ||
            assets.GetAssetInfo(request.AssetId) is not { } asset || artifact.Build.PreviewFor(asset) is not { } registration)
        {
            return Invalid();
        }
        var message = new ScriptRequest("", new FrameContext(0, request.FrameRate), 0, Artifact: artifact,
            ScriptId: registration.SourceId, Revision: version, LanguageId: LanguageCatalog.Current)
        {
            Preview = request, Assets = assets
        };
        var result = await SendAsync(message, timeout, token, log).ConfigureAwait(false);
        lock (projectGate)
        {
            if (version != revision || result.Changes is not null || result.EditorActions.Length != 0 ||
                result.Inspector is not null || result.Window is not null || result.Import is not null ||
                result.Success && (result.Preview is not { } frame || !frame.ValidFor(request, assets)))
            {
                return Invalid();
            }
        }
        return result;

        static ScriptResult Invalid() => ScriptResult.Failure("VM2034", LanguageCatalog.Get("InspectorResultInvalid"));
    }
}
