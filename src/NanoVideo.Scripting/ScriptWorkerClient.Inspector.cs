using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

public sealed partial class ScriptWorkerClient
{
    /// <summary>Runs a registered inspector or button action. Preview, inspectors and editing tools should use separate worker sessions.</summary>
    public async Task<ScriptResult> InspectAsync(InspectorRequest request, TimeSpan timeout, bool trusted,
        CancellationToken token = default, Action<ScriptLog>? log = null, AssetReader? assets = null)
    {
        ArgumentNullException.ThrowIfNull(request);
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
        if (artifact is null || artifact.Build.Diagnostics.Any(issue => issue.IsError) ||
            request.ButtonSource.HasValue == (request.Registration is not null) ||
            request.Registration is { } registration &&
                (!registration.Executable || !artifact.Build.Inspectors.Contains(registration) ||
                    registration.Drawer != (request.Field is not null)) ||
            request.ButtonSource is { } id && (request.Field is not null || request.Action is null ||
                artifact.Build.Files.GetValueOrDefault(id)?.Analysis?.Component?.Buttons.Any(button =>
                    button.Member == request.Action) != true))
        {
            return Failure();
        }
        var copy = request with
        {
            Inputs = SnapshotComponent(request.Inputs),
            Values = request.Values.ToDictionary(pair => pair.Key, pair =>
                pair.Value.Series is { } series ? pair.Value with { Series = [.. series] } : pair.Value)
        };
        var source = request.ButtonSource ?? request.Registration!.SourceId;
        var result = await SendAsync(new("", new FrameContext(0, new(1)), 0, Artifact: artifact,
            ScriptId: source, Revision: version, LanguageId: LanguageCatalog.Current, Inspector: copy) { Assets = assets },
            timeout, token, log).ConfigureAwait(false);
        if (!result.Success)
        {
            return result;
        }
        lock (projectGate)
        {
            if (version != revision || result.Inspector is not { } value || !value.ValidFor(copy))
            {
                return Failure();
            }
        }
        return result;

        static ScriptResult Failure() => ScriptResult.Failure("VM2034", LanguageCatalog.Get("InspectorResultInvalid"));
    }
}
