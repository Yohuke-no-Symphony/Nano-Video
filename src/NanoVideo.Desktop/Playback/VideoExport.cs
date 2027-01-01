using System.Diagnostics;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Export;
using NanoVideo.Export.Worker;
using NanoVideo.Localization;
using NanoVideo.Media;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Playback;

internal static class VideoExport
{
    internal static StudioTask CreateTask(VersionSnapshot snapshot, string output, bool trusted, bool overwrite, Guid? scopeId = null,
        Action<ScriptLog>? scriptLogged = null) =>
        CreateTask(snapshot, new ExportTarget(output), trusted, overwrite, scopeId, scriptLogged);

    internal static StudioTask CreateTask(VersionSnapshot snapshot, ExportTarget output, bool trusted, bool overwrite, Guid? scopeId = null,
        Action<ScriptLog>? scriptLogged = null, Action? beforeStart = null, VideoExportSettings? outputSettings = null)
    {
        return new("VideoExport", context =>
        {
            context.ReportProgress(new("PreparingExport"));
            var progress = new MediaTaskProgress(context);
            var token = context.CancellationToken;
            return Task.Run(() => RunFrozenAsync(snapshot, output, token, progress, trusted, overwrite,
                progress, progress.ReportBackend, context.EnterCommit, scriptLogged, beforeStart, outputSettings: outputSettings), token);
        }, $"{snapshot.File.Document.Name} · {Path.GetFileName(output.FullPath)}")
        {
            ScopeId = scopeId, Resources = [StudioTaskScope.FileResource(output.ResourcePath)]
        };
    }

    internal static async Task RunAsync(ProjectFile snapshot, string output, CancellationToken token,
        IProgress<double>? progress = null, bool trusted = false, bool overwrite = false,
        IProgress<SpectrumProgress>? spectrumProgress = null, Action<ExportEvent>? diagnostic = null,
        Action? enterCommit = null, Action<ScriptLog>? scriptLogged = null, string? versionId = null,
        VideoExportSettings? outputSettings = null)
    {
        token.ThrowIfCancellationRequested();
        var target = new ExportTarget(output);
        using var frozen = await VersionExport.FreezeAsync(snapshot, trusted, versionId, token).ConfigureAwait(false);
        await RunFrozenAsync(frozen, target, token, progress, trusted, overwrite, spectrumProgress, diagnostic,
            enterCommit, scriptLogged, outputSettings: outputSettings).ConfigureAwait(false);
    }

    internal static Task RunFrozenAsync(VersionSnapshot snapshot, ExportTarget output, CancellationToken token,
        IProgress<double>? progress, bool trusted, bool overwrite, IProgress<SpectrumProgress>? spectrumProgress,
        Action<ExportEvent>? diagnostic, Action? enterCommit, Action<ScriptLog>? scriptLogged,
        Action? beforeStart = null, Action<ExportEvent>? completed = null, ExportSettings? settings = null,
        VideoExportSettings? outputSettings = null)
    {
        token.ThrowIfCancellationRequested();
        var (started, frozen, fromCache) = snapshot.Preparation;
        var preparation = new ExportPreparation(started, frozen, Stopwatch.GetTimestamp(), fromCache, snapshot.FreezeProfile);
        snapshot.Verify();
        var file = snapshot.File;
        // Each job removes its own directory on completion. Keep output out of every other job's temporary directory too.
        if (output.IsWithin(Path.GetDirectoryName(file.DirectoryPath)!))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportInvalidPath"));
        }
        var document = settings is null ? file.Document : TimelineFiles.Capture(file.Document with { Export = settings });
        // A current render snapshot has already resolved the exact active dependency closure.
        // Editable and historical designs can contain additional fonts retained for editing.
        var activeOnly = started != 0 && snapshot.VersionId is null;
        var fonts = document.Resources.Where(r => !r.Missing && r.IsFont &&
                (activeOnly || ResourceReferences.IsReferenced(document, r.Id)))
            .ToDictionary(r => r.Id, r => AssetDisk.Resolve(file.DirectoryPath, r.Path));
        var inputs = document.Assets.Select(asset => AssetCatalog.Resolve(file, asset)).Concat(fonts.Values);
        return ExportClient.RunAsync(document, file.Path, inputs, output, trusted, overwrite, Report, token, enterCommit,
            fonts, snapshot.Inputs, beforeStart, outputSettings, preparation);

        void Report(ExportEvent value)
        {
            switch (value.Kind)
            {
                case ExportEventKind.Progress:
                case ExportEventKind.Completed:
                    if (value.Kind == ExportEventKind.Completed)
                    {
                        completed?.Invoke(value);
                    }
                    progress?.Report(value.Fraction);
                    break;
                case ExportEventKind.Spectrum:
                    spectrumProgress?.Report(new((SpectrumStage)value.Stage, value.Completed, value.Total));
                    break;
                case ExportEventKind.ScriptLog:
                    scriptLogged?.Invoke(value.Log!);
                    break;
                case ExportEventKind.Decoder:
                case ExportEventKind.Encoder:
                    diagnostic?.Invoke(value);
                    break;
            }
        }
    }
}
