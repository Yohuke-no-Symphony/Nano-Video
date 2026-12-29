using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

/// <summary>在独立进程中执行可信工程的 C# 节点。每个实例串行处理帧，复用最近编译的源码。</summary>
public sealed class ScriptWorkerClient : IAsyncDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly CancellationTokenSource lifetime = new();
    private Process? worker;
    private ScriptArtifact? project;
    private long revision;
    private long sentRevision = -1;

    public event Action<ScriptLog>? ScriptLogged;

    public void SetProject(IEnumerable<ScriptAsset> scripts) => SetProject(ProjectScripts.Compile(scripts));

    public void SetProject(ProjectScripts compiled)
    {
        project = compiled.Artifact;
        revision++;
    }

    public Task<ScriptResult> ExecuteAsync(string source, FrameContext frame, TimeSpan timeout,
        CancellationToken cancellationToken = default, IReadOnlyDictionary<string, float[]>? series = null, Guid? scriptId = null,
        IReadOnlyDictionary<string, Vector2>? vectors = null, Action<ScriptLog>? onLog = null)
    {
        return ExecuteAsync(source, frame, new Dictionary<string, double>(), timeout, cancellationToken, series, scriptId, vectors, onLog);
    }

    public Task<ScriptResult> ExecuteAsync(string source, FrameContext frame, double energy, TimeSpan timeout,
        CancellationToken cancellationToken = default, IReadOnlyDictionary<string, float[]>? series = null, Guid? scriptId = null,
        IReadOnlyDictionary<string, Vector2>? vectors = null, Action<ScriptLog>? onLog = null)
    {
        return ExecuteAsync(source, frame, new Dictionary<string, double> { ["energy"] = energy }, timeout,
            cancellationToken, series, scriptId, vectors, onLog);
    }

    public async Task<ScriptResult> ExecuteAsync(string source, FrameContext frame, IReadOnlyDictionary<string, double> inputs, TimeSpan timeout,
        CancellationToken cancellationToken = default, IReadOnlyDictionary<string, float[]>? series = null, Guid? scriptId = null,
        IReadOnlyDictionary<string, Vector2>? vectors = null, Action<ScriptLog>? onLog = null)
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
        Dictionary<string, float[]>? samples = null;
        if (series is { Count: > 0 })
        {
            // 上游可能在下一帧复用数组，排队和跨进程传输前固化本帧的值。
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

        ObjectDisposedException.ThrowIf(lifetime.IsCancellationRequested, this);
        using var request = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        await gate.WaitAsync(request.Token).ConfigureAwait(false);
        try
        {
            request.CancelAfter(timeout);
            // 进程启动和 JSON 编解码也留在后台，避免冷启动阻塞界面。
            var useProject = scriptId.HasValue && project?.Build.Files.ContainsKey(scriptId.Value) == true;
            var message = new ScriptRequest(useProject ? "" : source, frame, snapshot.GetValueOrDefault("energy"), snapshot, samples,
                useProject ? project : null, useProject ? scriptId : null, revision, LanguageCatalog.Current, vectorSnapshot);
            return await Task.Run(() => ExchangeAsync(message, onLog, request.Token), request.Token)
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
            await StopAsync().ConfigureAwait(false);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<ScriptResult> ExchangeAsync(ScriptRequest request, Action<ScriptLog>? onLog, CancellationToken cancellationToken)
    {
        if (worker is null || worker.HasExited)
        {
            worker?.Dispose();
            worker = null;
            worker = StartWorker();
            sentRevision = -1;
        }

        // Windows 上匿名管道的阻塞读取可能要等写端关闭才能结束。
        using var registration = cancellationToken.Register(static value => Terminate((Process)value!), worker);
        if (request.Artifact is not null && sentRevision == request.Revision)
        {
            request = request with { Artifact = null };
        }
        var json = JsonSerializer.Serialize(request);
        await worker.StandardInput.WriteLineAsync(json.AsMemory(), cancellationToken).ConfigureAwait(false);
        // 每批日志共用同一个请求截止时间，只有 Result 能结束这一帧。
        while (true)
        {
            var response = await worker.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (response is null)
            {
                throw new EndOfStreamException(LanguageCatalog.Get("ScriptWorkerExited"));
            }
            var message = JsonSerializer.Deserialize<ScriptResponse>(response);
            if (message is { Result: null, Log: { } log })
            {
                onLog?.Invoke(log);
                ScriptLogged?.Invoke(log);
                continue;
            }
            if (message is not { Result: { } result, Log: null })
            {
                throw new JsonException(LanguageCatalog.Get("ScriptWorkerInvalidResponse"));
            }
            sentRevision = request.ScriptId is null ? -1 : request.Revision;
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
            // 进程已自行退出。
        }
    }

    private async Task StopAsync()
    {
        if (worker is { } process)
        {
            worker = null;
            using (process)
            {
                Terminate(process);
                await process.WaitForExitAsync().ConfigureAwait(false);
            }
        }
    }
}
