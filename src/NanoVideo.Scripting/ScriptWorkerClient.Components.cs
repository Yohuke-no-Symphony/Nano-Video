using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

public sealed partial class ScriptWorkerClient
{
    /// <summary>Runs independent components for one source frame in order. Returns the executed prefix, including the first failure if any.</summary>
    public async Task<IReadOnlyList<ScriptResult>> ExecuteComponentsAsync(IReadOnlyList<ComponentCall> calls,
        TimeSpan timeout, bool trusted, CancellationToken cancellationToken = default, Action<ScriptLog>? onLog = null)
    {
        ArgumentNullException.ThrowIfNull(calls);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        cancellationToken.ThrowIfCancellationRequested();
        if (calls.Count == 0)
        {
            return [];
        }
        ScriptArtifact? artifact;
        long version;
        lock (projectGate)
        {
            artifact = project;
            version = revision;
        }
        var first = calls[0];
        if (!trusted || artifact is null || artifact.Build.Diagnostics.Any(issue => issue.IsError))
        {
            var error = !trusted ? ScriptResult.Failure("VM2013", LanguageCatalog.Get("PipelineScriptTrust")) :
                artifact is null ? ScriptResult.Failure("VM2011", LanguageCatalog.Get("ScriptComponentMissing")) :
                new ScriptResult(null, [], artifact.Build.Diagnostics);
            return [Locate(error, first.ScriptId, artifact?.Build.Files.GetValueOrDefault(first.ScriptId), first.Inputs)];
        }

        // Capture each instance's inputs before queueing. The worker still constructs each instance and calls Evaluate separately.
        first = Snapshot(first);
        var following = new ComponentCall[calls.Count - 1];
        var together = first.CanShareRequest(first, artifact.Build);
        for (var i = 0; i < following.Length; i++)
        {
            var item = Snapshot(calls[i + 1]);
            following[i] = item;
            together &= item.CanShareRequest(first, artifact.Build);
        }
        var completed = new List<ScriptResult>(calls.Count);
        if (!together)
        {
            foreach (var item in following.Prepend(first))
            {
                var step = await ExecuteComponentAsync(item.ScriptId, item.Frame, item.Inputs, timeout, trusted,
                    cancellationToken, onLog).ConfigureAwait(false);
                completed.Add(step);
                if (!step.Success)
                {
                    break;
                }
            }
            return completed;
        }

        var request = new ScriptRequest("", first.Frame, 0, Artifact: artifact, ScriptId: first.ScriptId,
            Revision: version, LanguageId: LanguageCatalog.Current, Component: first.Inputs)
        {
            Following = following.Length > 0 ? following : null
        };
        var result = await SendAsync(request, timeout, cancellationToken, onLog, completed).ConfigureAwait(false);
        completed.Add(result);
        // Yield to the host when logs are available. Older workers ignore Following and return only the first result. Resume at the first unexecuted item.
        while (result.Success && completed.Count <= following.Length)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var item = following[completed.Count - 1];
            result = await SendAsync(request with
            {
                ScriptId = item.ScriptId, Frame = item.Frame, Component = item.Inputs, Following = null
            }, timeout, cancellationToken, onLog).ConfigureAwait(false);
            completed.Add(result);
        }
        for (var i = 0; i < completed.Count; i++)
        {
            var item = i == 0 ? first : following[i - 1];
            completed[i] = Locate(completed[i], item.ScriptId, artifact.Build.Files.GetValueOrDefault(item.ScriptId), item.Inputs);
        }
        return completed;

        static ComponentCall Snapshot(ComponentCall call)
        {
            ArgumentNullException.ThrowIfNull(call.Frame);
            ArgumentNullException.ThrowIfNull(call.Inputs);
            return call with { Inputs = SnapshotComponent(call.Inputs) };
        }
    }
}
