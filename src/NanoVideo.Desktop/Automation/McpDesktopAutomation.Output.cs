using System.Text.Json;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Export;
using NanoVideo.Export.Worker;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Automation.McpInputs;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation
{
    partial void RegisterOutputTools()
    {
        Register("list_output_versions", McpAccess.Read,
            "List retained versions of one timeline, dependency checks and current script permission.",
            PageSchema("""{"timelineId":{"type":"string"}}""", "timelineId"), ListOutputVersionsAsync);
        Register("render_frame", McpAccess.Output,
            "Render a full-resolution PNG from a zero-based frame in the export range. Use a new absolute outputPath.",
            Schema("""
                {"timelineId":{"type":"string"},"frame":{"type":"integer","minimum":0},
                 "outputPath":{"type":"string"},"versionId":{"type":"string"}}
                """, "timelineId", "frame", "outputPath"), ProduceOutputAsync);
        Register("export_video", McpAccess.Output,
            "Export a verified MP4 to a new absolute path. Options are local to this job. Poll get_job for verification and warnings.",
            Schema("""
                {"timelineId":{"type":"string"},"outputPath":{"type":"string"},"versionId":{"type":"string"},
                 "options":{"type":"object","additionalProperties":false,
                    "properties":{"codec":{"enum":["h264","hevc"]},"encodeMode":{"enum":["auto","cpu","gpu"]},
                    "decodeMode":{"enum":["auto","cpu","gpu"]},"copyCompatibleAudio":{"type":"boolean"}}}}
                """, "timelineId", "outputPath"), ProduceOutputAsync);
    }

    private static ProjectFile OutputSource(McpCall call)
    {
        var id = Id(call.Args, "timelineId");
        if (!call.Studio.Document.Timelines.Any(t => t.Id == id))
        {
            throw new McpFailure("invalid_reference", "Unknown timeline.", new { timelineId = id });
        }
        return StudioOutputService.Select(call.Studio, id);
    }

    private static async Task<object> ListOutputVersionsAsync(McpCall call)
    {
        var file = OutputSource(call);
        var revision = call.Studio.Revision;
        var trusted = call.Studio.OutputTrusted;
        var token = call.Token;
        var list = await Task.Run(async () =>
        {
            var versions = new ProjectVersions(file);
            var output = ProjectVersions.OutputReference(file.Document.TimelineId);
            var rows = new List<object>();
            foreach (var names in versions.References().OrderBy(pair => pair.Key).GroupBy(pair => pair.Value))
            {
                token.ThrowIfCancellationRequested();
                var versionId = names.Key;
                ProjectVersion? saved = null;
                string? failure = null;
                var requiresTrust = false;
                try
                {
                    saved = await versions.DescribeAsync(versionId, token);
                    if (saved.TimelineId != file.Document.TimelineId)
                    {
                        continue;
                    }
                    requiresTrust = ScriptSources.Enumerate(await versions.ReadAsync(versionId, token)).Any();
                    await versions.VerifyAsync(versionId, token);
                }
                catch (Exception error) when (error is InvalidDataException or IOException or UnauthorizedAccessException or JsonException)
                {
                    if (saved is null && !names.Any(pair => pair.Key == output))
                    {
                        continue;
                    }
                    failure = error.Message;
                }
                rows.Add(new
                {
                    versionId, references = names.Select(pair => pair.Key), timelineId = file.Document.TimelineId,
                    timelineName = saved?.TimelineName, dependencies = saved?.Dependencies, requiresTrust,
                    available = failure is null && (!requiresTrust || trusted),
                    reason = failure is not null ? "missing_dependency" : requiresTrust && !trusted ? "script_untrusted" : null,
                    detail = failure
                });
            }
            return rows;
        }, token);
        call.Check();
        if (revision != call.Studio.Revision || trusted != call.Studio.OutputTrusted)
        {
            throw new McpFailure("revision_conflict", "Read the output versions again.");
        }
        return call.Page(list, "versions");
    }

    private static async Task<object> ProduceOutputAsync(McpCall call)
    {
        var frame = call.Name == "render_frame";
        var args = new McpEditArguments(call.Args);
        var file = OutputSource(call);
        var versionId = args.Optional("versionId");
        var path = LocalPath(call.Args, "outputPath");
        long? frameIndex = null;
        if (frame)
        {
            if (args.Has("options") || args.Get("frame").ValueKind != JsonValueKind.Number ||
                !args.Get("frame").TryGetInt64(out var index) || index < 0)
            {
                throw Invalid("frame");
            }
            frameIndex = index;
        }
        else if (args.Has("frame"))
        {
            throw Invalid("frame");
        }
        if (System.IO.File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null)
        {
            throw Exists(path);
        }
        if (!Directory.Exists(Path.GetDirectoryName(path)) ||
            !string.Equals(Path.GetExtension(path), frame ? ".png" : ".mp4", StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid("outputPath");
        }
        var target = frame ? ExportTarget.Frame(path, frameIndex!.Value) : new ExportTarget(path);
        if (target.Exists)
        {
            throw Exists(path);
        }
        var studio = call.Studio;
        var service = new StudioOutputService(studio, file);
        var token = call.Token;
        if (!service.Trusted && ScriptSources.Enumerate(file.Document).Any())
        {
            throw Untrusted();
        }
        if (versionId is null && studio.CompilationStatus is { } error)
        {
            throw new McpFailure("script_error", error);
        }
        call.Report(0, "freeze");
        try
        {
            using var frozen = await Task.Run(async () =>
            {
                if (TimelineFiles.HasExternalChanges(file))
                {
                    throw new McpFailure("external_changes", "Refresh the project in NanoVideo before exporting.");
                }
                if (versionId is not null)
                {
                    var versions = new ProjectVersions(file);
                    if (!versions.References().Values.Contains(versionId) ||
                        (await versions.DescribeAsync(versionId, token)).TimelineId != file.Document.TimelineId)
                    {
                        throw new McpFailure("invalid_reference", "Choose a retained version of the selected timeline.", new { versionId });
                    }
                    if (!service.Trusted && ScriptSources.Enumerate(await versions.ReadAsync(versionId, token)).Any())
                    {
                        throw Untrusted();
                    }
                }
                return await service.FreezeAsync(versionId, token);
            }, token);
            call.Check();
            var document = frozen.File.Document;
            var rate = document.FrameRate;
            var duration = document.Range.Duration(new TimelineEngine(document.Sequence).Duration);
            if (duration <= 0 || frameIndex is { } at && at >= FfmpegVideoWriter.FrameCount(document.Range.Start, duration, rate))
            {
                throw new McpFailure("invalid_time", "Select a frame in a non-empty export range.", new { frameIndex, duration, rate });
            }
            var settings = ExportOptions(args, document.Export);
            var log = studio.OutputLog(call.TaskContext.Id, versionId);
            var progress = new MediaTaskProgress(call.TaskContext);
            var warnings = new List<string>();
            string? encoderBackend = null;
            var decoderBackends = new HashSet<string>(StringComparer.Ordinal);
            ExportEvent? completed = null;
            void Verify()
            {
                call.CheckFrozen();
                if (!service.SessionCurrent)
                {
                    throw Untrusted();
                }
                if (System.IO.File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null)
                {
                    throw Exists(path);
                }
                target.Verify();
            }
            Verify();
            await Task.Run(() => VideoExport.RunFrozenAsync(frozen, target, token, progress, service.Trusted, false,
                progress, backend =>
                {
                    progress.ReportBackend(backend);
                    if (backend.Kind == ExportEventKind.Encoder)
                    {
                        encoderBackend = backend.Backend;
                    }
                    else if (backend.Kind == ExportEventKind.Decoder && backend.Backend is { } decoder)
                    {
                        decoderBackends.Add(decoder);
                    }
                    if (!string.IsNullOrWhiteSpace(backend.Message))
                    {
                        warnings.Add(backend.Message);
                    }
                }, () => Dispatcher.UIThread.Invoke(() =>
                {
                    Verify();
                    call.EnterCommit(frozen: true);
                }), log, () => Dispatcher.UIThread.Invoke(Verify), terminal => completed = terminal, settings), token);
            var report = completed!.Report!;
            string? retainedVersionId = null;
            if (!frame && StudioOutputService.ShouldRetain(frozen))
            {
                call.Report(.99, "retain");
                try
                {
                    retainedVersionId = (await Task.Run(() => service.RetainAsync(frozen, CancellationToken.None))).Id;
                }
                catch (Exception warning) when (warning is IOException or InvalidDataException or UnauthorizedAccessException or
                    InvalidOperationException or OperationCanceledException or JsonException)
                {
                    warnings.Add("version_retention_failed: " + warning.Message);
                }
            }
            return new
            {
                jobId = call.TaskContext.Id, outputPath = target.FullPath, document.TimelineId, document.TimelineName,
                versionId, retainedVersionId, frozenRevision = service.Revision, document.Range, frameRate = rate,
                frame = report.FrameIndex, sourceSeconds = frameIndex is { } i ?
                    document.Range.Start + i * (double)rate.Denominator / rate.Numerator : (double?)null,
                report.Width, report.Height, report.FrameCount, report.DurationSeconds, report.HasAudio, report.Codec,
                encoderBackend, decoderBackends = decoderBackends.Order(StringComparer.Ordinal).ToArray(),
                completed.Bytes, verified = true, warnings
            };
        }
        catch (OutputConflictException conflict)
        {
            throw new McpFailure("version_conflict", conflict.Message,
                new { file.Document.TimelineId, conflict.VariantIds, next = "list_output_versions" });
        }
        catch (IOException) when (System.IO.File.Exists(path) || Directory.Exists(path) || new FileInfo(path).LinkTarget is not null)
        {
            throw Exists(path);
        }
        catch (Exception failure) when (failure is FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
        {
            throw new McpFailure("missing_dependency", failure.Message, new { file.Document.TimelineId, versionId });
        }
    }

    private static ExportSettings ExportOptions(McpEditArguments args, ExportSettings defaults)
    {
        if (!args.Has("options"))
        {
            return defaults;
        }
        var options = args.Object("options");
        if (options.Data.EnumerateObject().Any(p => p.Name is not ("codec" or "encodeMode" or "decodeMode" or "copyCompatibleAudio")))
        {
            throw Invalid("options");
        }
        return new(options.Optional("codec") switch
        {
            "h264" => false,
            "hevc" => true,
            null => defaults.Hevc,
            _ => throw Invalid("codec")
        }, options.Has("encodeMode") ? options.Kind<HardwareMode>("encodeMode") : defaults.EncodeMode,
            options.Flag("copyCompatibleAudio", defaults.CopyCompatibleAudio),
            options.Has("decodeMode") ? options.Kind<HardwareMode>("decodeMode") : defaults.DecodeMode);
    }

    private static McpFailure Untrusted() => new("script_untrusted", "Review script trust in NanoVideo before rendering.");
    private static McpFailure Exists(string path) => new("output_exists", "Choose a new output path.", new { outputPath = path });
}
