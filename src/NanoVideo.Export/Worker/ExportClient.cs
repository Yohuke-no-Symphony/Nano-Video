using System.Diagnostics;
using System.Text;
using System.Text.Json;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export.Worker;

/// <summary>Submits an offscreen export and moves the temporary output into place only after the matching job succeeds.</summary>
public static class ExportClient
{
    /// <summary>Freezes the current project and script permissions and launches the export worker from the same directory.</summary>
    public static Task RunAsync(ProjectDocument snapshot, string projectPath, IEnumerable<string> assets,
        string output, bool trusted, bool overwrite, Action<ExportEvent> report, CancellationToken token,
        Action? enterCommit = null, IReadOnlyDictionary<Guid, string>? fonts = null, IEnumerable<string>? protectedInputs = null) =>
        RunAsync(snapshot, projectPath, assets, new ExportTarget(output), trusted, overwrite, report, token, enterCommit,
            fonts, protectedInputs);

    public static async Task RunAsync(ProjectDocument snapshot, string projectPath, IEnumerable<string> assets,
        ExportTarget output, bool trusted, bool overwrite, Action<ExportEvent> report, CancellationToken token,
        Action? enterCommit = null, IReadOnlyDictionary<Guid, string>? fonts = null, IEnumerable<string>? protectedInputs = null,
        Action? beforeStart = null, VideoExportSettings? settings = null, ExportPreparation preparation = default)
    {
        token.ThrowIfCancellationRequested();
        var profile = !output.FrameIndex.HasValue && ExportProfile.OpenForWorker() is { } metrics
            ? new ExportClientProfile(metrics, preparation) : null;
        if (!output.FrameIndex.HasValue)
        {
            // Validate overrides before queuing. The worker diagnoses legacy timeline defaults in the requested language.
            settings?.Validate(output.FullPath);
            settings ??= VideoExportSettings.From(snapshot);
        }
        var jobId = Guid.NewGuid();
        using var target = new ExportDestination(output, assets, overwrite, jobId, protectedInputs);
        if (profile is not null)
        {
            profile.CopyStarted = Stopwatch.GetTimestamp();
        }
        var hashes = new Dictionary<Guid, string>();
        foreach (var (id, source) in fonts ?? new Dictionary<Guid, string>())
        {
            token.ThrowIfCancellationRequested();
            var destination = Path.Combine(Path.GetDirectoryName(target.TemporaryPath)!, $"{id:N}.font");
            File.Copy(source, destination);
            using var stream = File.OpenRead(destination);
            hashes[id] = Convert.ToHexString(await System.Security.Cryptography.SHA256.HashDataAsync(stream, token));
        }
        if (profile is not null)
        {
            profile.FontsCopied = Stopwatch.GetTimestamp();
        }
        var request = new ExportRequest(ExportRequest.PROTOCOL_VERSION, jobId, Path.GetFullPath(projectPath),
            snapshot, snapshot.Graph, target.TemporaryPath, trusted, LanguageCatalog.Current)
        {
            FontHashes = hashes, FrameIndex = output.FrameIndex, Settings = settings
        };
        var payload = JsonSerializer.Serialize(request);
        token.ThrowIfCancellationRequested();
        var name = OperatingSystem.IsWindows() ? "nv-exporter.exe" : "nv-exporter";
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, name))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = AppContext.BaseDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            ArgumentList = { "--export-worker" }
        };
        beforeStart?.Invoke();
        token.ThrowIfCancellationRequested();
        if (profile is not null)
        {
            profile.Launch = Stopwatch.GetTimestamp();
        }
        using var process = Process.Start(start) ?? throw new IOException(LanguageCatalog.Get("ExportWorkerStartFailed"));
        var errors = process.StandardError.ReadToEndAsync();
        var sent = false;
        try
        {
            await process.StandardInput.WriteLineAsync(payload.AsMemory(), token).WaitAsync(token).ConfigureAwait(false);
            if (profile is not null)
            {
                profile.Sent = Stopwatch.GetTimestamp();
            }
            sent = true;
            var result = await ReceiveAsync(process.StandardOutput, jobId, report, token).ConfigureAwait(false);
            await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(5), token).ConfigureAwait(false);
            if (profile is not null)
            {
                profile.Exited = Stopwatch.GetTimestamp();
            }
            token.ThrowIfCancellationRequested();
            var diagnostics = (await errors.ConfigureAwait(false)).Trim();
            if (result is { Kind: ExportEventKind.Failed })
            {
                throw new InvalidOperationException(result.Message);
            }
            if (process.ExitCode != 0 || result is null)
            {
                throw new IOException(LanguageCatalog.Format("ExportWorkerExitFailed", process.ExitCode, diagnostics));
            }
            if (result.Report is not { } verified || verified.FrameIndex != output.FrameIndex ||
                verified.Width != (settings?.Geometry.Width ?? snapshot.Width) ||
                verified.Height != (settings?.Geometry.Height ?? snapshot.Height) ||
                verified.FrameCount <= 0 || verified.DurationSeconds < 0 || !double.IsFinite(verified.DurationSeconds) ||
                (output.FrameIndex.HasValue ? verified.Codec != "png" || verified.FrameCount != 1 :
                    verified.Codec != VideoExportCapabilities.Get(settings!.Codec).Name ||
                    verified.FrameRate != settings.FrameRate || verified.Container != settings.Container ||
                    verified.Alpha != settings.Alpha || settings.Audio == AudioExportMode.None && verified.HasAudio))
            {
                throw new InvalidDataException(LanguageCatalog.Get("ExportResultInvalid"));
            }
            if (profile is not null)
            {
                profile.Committing = Stopwatch.GetTimestamp();
            }
            target.Commit(result.Bytes, token, enterCommit);
            if (verified.Timings is { } timings)
            {
                profile?.Save(jobId, timings);
                result = result with { Report = verified with { Timings = null } };
            }
            report(result);
        }
        finally
        {
            if (!process.HasExited)
            {
                await StopAsync(process, sent).ConfigureAwait(false);
            }
            await errors.ConfigureAwait(false);
        }
    }

    internal static async Task<ExportEvent?> ReceiveAsync(TextReader stream, Guid jobId, Action<ExportEvent> report,
        CancellationToken token)
    {
        ExportEvent? result = null;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var timeout = result is null ? Timeout.InfiniteTimeSpan : TimeSpan.FromSeconds(5);
            var line = await stream.ReadLineAsync(token).AsTask().WaitAsync(timeout, token).ConfigureAwait(false);
            if (line is null)
            {
                return result;
            }
            var current = JsonSerializer.Deserialize<ExportEvent>(line);
            if (current is null || current.JobId != jobId || current.Version != ExportRequest.PROTOCOL_VERSION ||
                !Enum.IsDefined(current.Kind) || result is not null ||
                (current.Kind == ExportEventKind.ScriptLog) != (current.Log is not null) ||
                current is { Kind: ExportEventKind.Progress, Fraction: < 0 or >= 1 } ||
                current.Kind == ExportEventKind.Completed && (current.Bytes <= 0 || current.Fraction != 1))
            {
                throw new InvalidDataException(LanguageCatalog.Get("ExportWorkerInvalidMessage"));
            }
            if (current.Kind is ExportEventKind.Failed or ExportEventKind.Completed)
            {
                result = current;
            }
            else
            {
                report(current);
            }
        }
    }

    private static async Task StopAsync(Process process, bool sent)
    {
        try
        {
            if (sent)
            {
                process.StandardInput.Close();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
                return;
            }
        }
        catch (Exception error) when (error is TimeoutException or IOException)
        {
        }
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
        }
        await process.WaitForExitAsync().ConfigureAwait(false);
    }
}
