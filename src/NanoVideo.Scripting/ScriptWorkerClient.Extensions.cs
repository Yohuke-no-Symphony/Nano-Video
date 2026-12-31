using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

public sealed partial class ScriptWorkerClient
{
    public Task<ScriptResult> ImportAsync(AssetImportRequest request, TimeSpan timeout, bool trusted,
        CancellationToken token = default, Action<ScriptLog>? log = null, AssetReader? assets = null,
        Action<double, string>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var message = new ScriptRequest("", new(0, new(1)), 0) { Import = request, Assets = assets };
        return ExecuteExtensionAsync(message, timeout, trusted, token, item =>
        {
            if (item.ImportProgress is { } fraction)
            {
                progress?.Invoke(fraction, item.Message);
            }
            else
            {
                log?.Invoke(item);
            }
        });
    }

    public Task<ScriptResult> ExecuteMenuAsync(MenuRequest request, EditorSnapshot snapshot, EditorSelection selection,
        TimeSpan timeout, bool trusted, CancellationToken token = default, Action<ScriptLog>? log = null,
        AssetReader? assets = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(selection);
        var message = new ScriptRequest("", new(0, snapshot.FrameRate), 0, Editor: snapshot, Selection: selection)
        {
            Menu = request, Assets = assets
        };
        return ExecuteExtensionAsync(message, timeout, trusted, token, log);
    }

    private async Task<ScriptResult> ExecuteExtensionAsync(ScriptRequest message, TimeSpan timeout, bool trusted,
        CancellationToken token, Action<ScriptLog>? log)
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
        if (artifact is null || artifact.Build.Diagnostics.Any(issue => issue.IsError))
        {
            return Invalid();
        }
        Guid id;
        if (message.Import is { } source && source.SourceId != Guid.Empty &&
            artifact.Build.Importers.FirstOrDefault(item => item.Id == source.Id) is { } importer &&
            importer.Extensions.Contains(Path.GetExtension(source.Path), StringComparer.OrdinalIgnoreCase))
        {
            id = importer.ScriptId;
        }
        else if (message.Menu is { } menu && message.Editor is { } snapshot && message.Selection?.IsValidFor(snapshot) == true &&
            artifact.Build.MenuItems.FirstOrDefault(item => item.Path == menu.Path && !item.Validate) is { } entry)
        {
            id = entry.ScriptId;
        }
        else
        {
            return Invalid();
        }
        var result = await SendAsync(message with
        {
            ScriptId = id, Artifact = artifact, Revision = version, LanguageId = LanguageCatalog.Current
        }, timeout, token, log).ConfigureAwait(false);
        lock (projectGate)
        {
            if (version != revision || result.Success &&
                (message.Import is not null && result.Import is not { Objects: not null, Dependencies: not null } ||
                 message.Menu is { } action && (result.MenuEnabled is null ||
                     (!action.Validate && result.MenuEnabled == true
                         ? result.Changes?.IsValidFor(message.Editor!) != true
                         : result.Changes is not null || result.EditorActions.Length != 0))))
            {
                return Invalid();
            }
        }
        return result;

        static ScriptResult Invalid() => ScriptResult.Failure("VM2053", LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
    }
}
