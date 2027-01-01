using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

/// <summary>Runs trusted project nodes, components and editing tools in a separate process. Each instance serializes requests and reuses compilation results.</summary>
public sealed partial class ScriptWorkerClient : IAsyncDisposable
{
    private readonly AssetReader? runtimeAssets;
    private AssetReader? sentAssets;
    private EditorSnapshot? sentWindowSnapshot;
    private long assetRevision;
    private long assetReadSequence;

    public ScriptWorkerClient()
    {
    }

    /// <summary>Binds the runtime worker to an immutable asset snapshot. Create a new session when preview or export changes versions.</summary>
    public ScriptWorkerClient(AssetReader assets)
    {
        ArgumentNullException.ThrowIfNull(assets);
        runtimeAssets = assets;
    }

    private readonly Lock projectGate = new();
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private Process? worker;
    private ScriptArtifact? project;
    private SimulationHistory history = new();
    private long revision;
    private long sentRevision = -1;
    private long componentRequestCount;
    private long workerStartCount;
    private int workerProcessId;

    public event Action<ScriptLog>? ScriptLogged;
    public long ComponentRequestCount => Interlocked.Read(ref componentRequestCount);
    public long WorkerStartCount => Interlocked.Read(ref workerStartCount);
    public int? WorkerProcessId => Volatile.Read(ref workerProcessId) is var id && id > 0 ? id : null;

    public void SetProject(IEnumerable<ScriptAsset> scripts) => SetProject(ProjectScripts.Compile(scripts));

    public void SetProject(ProjectScripts compiled)
    {
        lock (projectGate)
        {
            project = compiled.Artifact;
            history = new();
            revision++;
        }
    }

    /// <summary>Runs one component instance from a compiled, trusted project after copying all frame inputs before queueing.</summary>
    public Task<ScriptResult> ExecuteComponentAsync(Guid scriptId, FrameContext frame, ComponentInputs inputs,
        TimeSpan timeout, bool trusted, CancellationToken cancellationToken = default, Action<ScriptLog>? onLog = null,
        ComponentSimulation? simulation = null)
    {
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(inputs);
        return InvokeProjectAsync(scriptId, new("", frame, 0, Component: inputs), timeout, trusted,
            cancellationToken, onLog, simulation);
    }

    /// <summary>Computes a proposed edit in an authorized worker. The caller must revalidate and apply it after confirmation.</summary>
    public Task<ScriptResult> PlanAsync(Guid scriptId, EditorSnapshot snapshot, EditorSelection selection,
        TimeSpan timeout, bool trusted, CancellationToken cancellationToken = default, Action<ScriptLog>? onLog = null,
        AssetReader? assets = null)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(selection);
        var request = new ScriptRequest("", new(0, snapshot.FrameRate), 0, Editor: snapshot, Selection: selection)
        {
            Assets = assets
        };
        return InvokeProjectAsync(scriptId, request, timeout, trusted, cancellationToken, onLog);
    }

    private async Task<ScriptResult> InvokeProjectAsync(Guid scriptId, ScriptRequest request,
        TimeSpan timeout, bool trusted, CancellationToken cancellationToken, Action<ScriptLog>? onLog,
        ComponentSimulation? simulation = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        cancellationToken.ThrowIfCancellationRequested();
        ScriptArtifact? artifact;
        SimulationHistory cache;
        long version;
        lock (projectGate)
        {
            artifact = project;
            cache = history;
            version = revision;
        }
        var entry = artifact?.Build.Files.GetValueOrDefault(scriptId);
        if (!trusted)
        {
            return Located(ScriptResult.Failure("VM2013", LanguageCatalog.Get("PipelineScriptTrust")));
        }
        if (artifact is not null && artifact.Build.Diagnostics.Any(issue => issue.IsError))
        {
            return Located(new(null, [], artifact.Build.Diagnostics));
        }
        if (request.Editor is { } editor)
        {
            if (entry?.EditorMenu is null)
            {
                return Located(ScriptResult.Failure("VM2022", LanguageCatalog.Get("ScriptEditorToolMissing")));
            }
            if (request.Selection is not { } selection || !selection.IsValidFor(editor))
            {
                return Located(ScriptResult.Failure("VM2024", LanguageCatalog.Get("ScriptEditorToolInput")));
            }
            var index = Math.Floor(Math.BitIncrement(selection.Time * editor.FrameRate.Numerator / editor.FrameRate.Denominator));
            if (index >= long.MaxValue)
            {
                return Located(ScriptResult.Failure("VM2024", LanguageCatalog.Get("ScriptEditorToolInput")));
            }
            request = request with { Frame = new((long)index, editor.FrameRate) };
        }
        else if (entry?.ComponentMenu is null || request.Component is null)
        {
            return Located(ScriptResult.Failure("VM2011", LanguageCatalog.Get("ScriptComponentMissing")));
        }
        else
        {
            request = request with { Component = SnapshotComponent(request.Component) };
        }
        var message = request with
        {
            Artifact = artifact, ScriptId = scriptId, Revision = version, LanguageId = LanguageCatalog.Current
        };
        var result = entry.Analysis?.Component?.SimulationRate is { } rate
            ? await SimulateAsync(message, rate, simulation, cache, timeout, cancellationToken, onLog).ConfigureAwait(false)
            : await SendAsync(message, timeout, cancellationToken, onLog).ConfigureAwait(false);
        if (request.Editor is { } original && result.Success && result.Changes?.IsValidFor(original) != true)
        {
            return Located(ScriptResult.Failure("VM2023", LanguageCatalog.Get("ScriptEditorToolResult")));
        }
        return Located(result);

        ScriptResult Located(ScriptResult result) => Locate(result, scriptId, entry, request.Component);
    }

    private static ScriptResult Locate(ScriptResult result, Guid scriptId, ScriptEntry? entry, ComponentInputs? component) =>
        result.Diagnostics.Length == 0 ? result : result with
        {
            Diagnostics = result.Diagnostics.Select(issue => issue with
            {
                ScriptId = issue.ScriptId ?? scriptId,
                FilePath = issue.FilePath ?? entry?.Path,
                ComponentId = component?.InstanceId,
                ObjectId = component?.ObjectId
            }).ToArray()
        };

    private static ComponentInputs SnapshotComponent(ComponentInputs inputs)
    {
        var snapshot = inputs with
        {
            Fields = inputs.Fields?.Copy(),
            Parameters = new Dictionary<string, PropertyValue>(inputs.Parameters),
            Objects = new Dictionary<string, Guid>(inputs.Objects),
            Music = new Dictionary<string, double>(inputs.Music),
            Series = SnapshotSeries(inputs.Series) ?? new Dictionary<string, float[]>()
        };
        if (snapshot.InstanceId == Guid.Empty || snapshot.ObjectId == Guid.Empty ||
            snapshot.Parameters.Values.Any(value => !value.IsValid) || snapshot.Music.Values.Any(value => !double.IsFinite(value)))
        {
            throw new ArgumentOutOfRangeException(nameof(inputs));
        }
        return snapshot;
    }

    public Task<ScriptResult> ExecuteAsync(string source, FrameContext frame, TimeSpan timeout,
        CancellationToken cancellationToken = default, IReadOnlyDictionary<string, float[]>? series = null, Guid? scriptId = null,
        IReadOnlyDictionary<string, Vector2>? vectors = null, Action<ScriptLog>? onLog = null,
        IReadOnlyDictionary<string, Vector3>? vectors3 = null)
    {
        return ExecuteAsync(source, frame, new Dictionary<string, double>(), timeout, cancellationToken, series, scriptId, vectors, onLog, vectors3);
    }

    public Task<ScriptResult> ExecuteAsync(string source, FrameContext frame, double energy, TimeSpan timeout,
        CancellationToken cancellationToken = default, IReadOnlyDictionary<string, float[]>? series = null, Guid? scriptId = null,
        IReadOnlyDictionary<string, Vector2>? vectors = null, Action<ScriptLog>? onLog = null,
        IReadOnlyDictionary<string, Vector3>? vectors3 = null)
    {
        return ExecuteAsync(source, frame, new Dictionary<string, double> { ["energy"] = energy }, timeout,
            cancellationToken, series, scriptId, vectors, onLog, vectors3);
    }

    public Task<ScriptResult> ExecuteAsync(string source, FrameContext frame, IReadOnlyDictionary<string, double> inputs, TimeSpan timeout,
        CancellationToken cancellationToken = default, IReadOnlyDictionary<string, float[]>? series = null, Guid? scriptId = null,
        IReadOnlyDictionary<string, Vector2>? vectors = null, Action<ScriptLog>? onLog = null,
        IReadOnlyDictionary<string, Vector3>? vectors3 = null) =>
        ExecuteGraphAsync(source, frame, inputs, timeout, cancellationToken, false, series, scriptId, vectors, onLog, vectors3);

    /// <summary>Evaluate every script normally. For unused history layers, send only outputs that can affect subsequent frames.</summary>
    public async Task<ScriptResult> ExecuteGraphAsync(string source, FrameContext frame, IReadOnlyDictionary<string, double> inputs, TimeSpan timeout,
        CancellationToken cancellationToken, bool historyOnly, IReadOnlyDictionary<string, float[]>? series = null, Guid? scriptId = null,
        IReadOnlyDictionary<string, Vector2>? vectors = null, Action<ScriptLog>? onLog = null,
        IReadOnlyDictionary<string, Vector3>? vectors3 = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(timeout, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(inputs);
        var snapshot = new Dictionary<string, double>(inputs);
        if (snapshot.Values.Any(value => !double.IsFinite(value)))
        {
            throw new ArgumentOutOfRangeException(nameof(inputs));
        }
        var vectorSnapshot = vectors is { Count: > 0 } ? new Dictionary<string, Vector2>(vectors) : null;
        if (vectorSnapshot?.Values.Any(value => !value.IsFinite) == true)
        {
            throw new ArgumentOutOfRangeException(nameof(vectors));
        }
        var triples = vectors3 is { Count: > 0 } ? new Dictionary<string, Vector3>(vectors3) : null;
        if (triples?.Values.Any(value => !value.IsFinite) == true)
        {
            throw new ArgumentOutOfRangeException(nameof(vectors3));
        }
        var samples = SnapshotSeries(series);
        ScriptRequest message;
        lock (projectGate)
        {
            var entry = scriptId.HasValue ? project?.Build.Files.GetValueOrDefault(scriptId.Value) : null;
            if (entry?.ComponentMenu is not null)
            {
                return ScriptResult.Failure("VM2011", LanguageCatalog.Get("ScriptComponentMissing"));
            }
            if (entry?.EditorMenu is not null)
            {
                return ScriptResult.Failure("VM2022", LanguageCatalog.Get("ScriptEditorToolMissing"));
            }
            message = new ScriptRequest(entry is null ? source : "", frame, snapshot.GetValueOrDefault("energy"), snapshot, samples,
                entry is null ? null : project, entry is null ? null : scriptId, revision, LanguageCatalog.Current, vectorSnapshot,
                Vectors3: triples) { HistoryOnly = historyOnly };
        }
        return await SendAsync(message, timeout, cancellationToken, onLog).ConfigureAwait(false);
    }

    private static Dictionary<string, float[]>? SnapshotSeries(IReadOnlyDictionary<string, float[]>? series)
    {
        Dictionary<string, float[]>? samples = null;
        if (series is { Count: > 0 })
        {
            // Upstream code may reuse arrays next frame. Capture current values before queueing or sending them across processes.
            samples = new(series.Count);
            foreach (var (id, sourceValues) in series)
            {
                ArgumentNullException.ThrowIfNull(sourceValues);
                var values = sourceValues.ToArray();
                if (values.Any(value => !float.IsFinite(value)))
                {
                    throw new ArgumentOutOfRangeException(nameof(series), LanguageCatalog.Format("ScriptNonFiniteSeries", id));
                }
                samples.Add(id, values);
            }
        }

        return samples;
    }

    private async Task<ScriptResult> SendAsync(ScriptRequest message, TimeSpan timeout,
        CancellationToken cancellationToken, Action<ScriptLog>? onLog, List<ScriptResult>? completed = null)
    {
        ObjectDisposedException.ThrowIf(lifetime.IsCancellationRequested, this);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        await gate.WaitAsync(request.Token).ConfigureAwait(false);
        try
        {
            request.CancelAfter(timeout);
            // Keep process startup and JSON serialization off the UI thread to avoid blocking cold starts.
            var token = request.Token;
            return await Task.Run(() => ExchangeAsync(message, onLog, request, timeout, completed), token)
                .ConfigureAwait(false);
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or JsonException or Win32Exception)
        {
            await StopAsync().ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            lifetime.Token.ThrowIfCancellationRequested();
            if (request.IsCancellationRequested)
            {
                throw new TimeoutException(LanguageCatalog.Get("ScriptWorkerTimeout"), error);
            }
            return ScriptResult.Failure("VM1002", LanguageCatalog.Format("ScriptWorkerUnavailable", error.Message));
        }
        catch when (message.Component is not null || message.Assets is not null || runtimeAssets is not null)
        {
            // If a callback fails, the pipe may be waiting for a reply or holding the previous result. Discard it before the next evaluation.
            await StopAsync().ConfigureAwait(false);
            throw;
        }
        finally
        {
            gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await lifetime.CancelAsync().ConfigureAwait(false);
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopAsync(graceful: true).ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<ScriptResult> ExchangeAsync(ScriptRequest request, Action<ScriptLog>? onLog,
        CancellationTokenSource deadline, TimeSpan timeout, List<ScriptResult>? completed)
    {
        var cancellationToken = deadline.Token;
        if (worker is null || worker.HasExited)
        {
            Volatile.Write(ref workerProcessId, 0);
            worker?.Dispose();
            worker = null;
            worker = StartWorker();
            Volatile.Write(ref workerProcessId, worker.Id);
            Interlocked.Increment(ref workerStartCount);
            sentRevision = -1;
            sentAssets = null;
            sentWindowSnapshot = null;
            assetReadSequence = 0;
        }

        // On Windows, a blocking read from an anonymous pipe may wait until the writer closes.
        using var registration = cancellationToken.Register(static value => Terminate((Process)value!), worker);
        var compilation = request.Artifact?.Build.Key;
        if (request.Artifact is not null && sentRevision == request.Revision)
        {
            request = request with { Artifact = null };
        }
        var assets = request.Assets ?? runtimeAssets;
        if (assets is not null)
        {
            var changed = !ReferenceEquals(assets, sentAssets);
            request = request with
            {
                Directory = changed ? assets.Directory : null,
                AssetRevision = changed ? ++assetRevision : assetRevision
            };
        }
        // The immutable snapshot can span hundreds of layers. Reuse it only within this live worker and build.
        var editor = request.Editor;
        if (request.Window is not null && request.Artifact is null && ReferenceEquals(editor, sentWindowSnapshot))
        {
            request = request with { Editor = null };
        }
        var json = JsonSerializer.Serialize(request);
        await worker.StandardInput.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
        if (request.Component is not null)
        {
            Interlocked.Increment(ref componentRequestCount);
        }
        // Each component has its own timeout. Logging cannot extend it.
        while (true)
        {
            var response = await worker.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (response is null)
            {
                throw new EndOfStreamException(LanguageCatalog.Get("ScriptWorkerExited"));
            }
            var message = ScriptResponse.Deserialize(response);
            if (message?.AssetRead is { } read)
            {
                if (message is not { Result: null, Log: null, NextComponent: null } || assets is null ||
                    read.Revision != request.AssetRevision || read.Sequence != ++assetReadSequence || read.Request is null ||
                    assets.GetAssetInfo(read.Request.Id) is null)
                {
                    throw new JsonException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
                }
                ScriptAssetReply reply;
                try
                {
                    reply = new(read.Revision, read.Sequence, assets.Read(read.Request));
                }
                catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException
                    or UnauthorizedAccessException or InvalidOperationException or JsonException or ArgumentException)
                {
                    reply = new(read.Revision, read.Sequence, null, error.Message);
                }
                var payload = JsonSerializer.Serialize(reply);
                await worker.StandardInput.WriteLineAsync(payload.AsMemory(), cancellationToken).ConfigureAwait(false);
                continue;
            }
            if (message is { Result: null, Log: { } log, NextComponent: null })
            {
                var owner = completed is { Count: > 0 } ? request.Following![completed.Count - 1].Inputs : request.Component;
                if (log.WorkerProcessId != worker.Id || log.Compilation != compilation ||
                    owner is not null && (log.ComponentId != owner.InstanceId || log.ObjectId != owner.ObjectId ||
                        log.FrameIndex != request.Frame.FrameIndex))
                {
                    throw new JsonException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
                }
                onLog?.Invoke(log);
                ScriptLogged?.Invoke(log);
                continue;
            }
            if (message is not { Result: { } result, Log: null })
            {
                throw new JsonException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
            }
            if (result.Success && (result.WorkerProcessId != worker.Id || result.Compilation != compilation))
            {
                throw new JsonException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
            }
            if (result.EditorActions is null ||
                result.EditorActions.Any(action => action is null || assets is null || !action.ValidFor(assets, result.Changes) ||
                    editor is null && action.Kind != EditorActionKind.Ping) ||
                result.Inspector is { } inspector && (inspector.EditorActions is null ||
                    inspector.EditorActions.Any(action => action is null || assets is null || !action.ValidFor(assets))))
            {
                throw new JsonException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
            }
            sentAssets = assets;
            sentWindowSnapshot = result.Success && request.Window is not null ? editor : null;
            if (message.NextComponent is { } next)
            {
                if (!result.Success || completed is null || request.Following is not { } following ||
                    next != completed.Count + 1 || next > following.Length)
                {
                    throw new JsonException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
                }
                completed.Add(result);
                deadline.CancelAfter(timeout);
                continue;
            }
            if (request.ScriptId.HasValue)
            {
                sentRevision = result.Compilation is null ? -1 : request.Revision;
            }
            return result;
        }
    }

    private static Process StartWorker()
    {
        var fileName = typeof(ScriptWorkerClient).Assembly.GetName().Name + (OperatingSystem.IsWindows() ? ".exe" : "");
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, fileName))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { Program.WORKER_ARGUMENT }
        };
        return Process.Start(start) ?? throw new IOException(LanguageCatalog.Get("ScriptWorkerStartFailed"));
    }

    private static void Terminate(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
            // The process has already exited.
        }
    }

    private async Task StopAsync(bool graceful = false)
    {
        if (worker is { } process)
        {
            Volatile.Write(ref workerProcessId, 0);
            worker = null;
            using (process)
            {
                if (graceful && !process.HasExited)
                {
                    // Let the worker's finally block release instance resources. The host must still be able to exit if a user script hangs in Dispose.
                    try
                    {
                        process.StandardInput.Close();
                        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        await process.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
                        return;
                    }
                    catch (Exception error) when (error is OperationCanceledException or IOException)
                    {
                        // The pipe broke or the script exceeded the shutdown timeout.
                    }
                }
                Terminate(process);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
        }
    }
}
