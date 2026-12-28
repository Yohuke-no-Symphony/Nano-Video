using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Export.Worker;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Playback;

internal static class VideoExport
{
    internal static StudioTask CreateTask(ProjectFile snapshot, string output, bool trusted, bool overwrite, Guid? scopeId = null)
    {
        return new("VideoExport", context =>
        {
            context.ReportProgress(new("PreparingExport"));
            var progress = new MediaTaskProgress(context);
            var token = context.CancellationToken;
            return Task.Run(() => RunAsync(snapshot, output, token, progress, trusted, overwrite,
                progress, progress.ReportBackend, context.EnterCommit), token);
        }, $"{snapshot.Document.Name} · {Path.GetFileName(output)}")
        {
            ScopeId = scopeId, Resources = [StudioTaskScope.FileResource(output)]
        };
    }

    internal static Task RunAsync(ProjectFile snapshot, string output, CancellationToken token,
        IProgress<double>? progress = null, bool trusted = false, bool overwrite = false,
        IProgress<SpectrumProgress>? spectrumProgress = null, Action<ExportEvent>? diagnostic = null,
        Action? enterCommit = null)
    {
        token.ThrowIfCancellationRequested();
        var file = TimelineFiles.Prepare(snapshot);
        var document = TimelineFiles.Capture(file.Document);
        return ExportClient.RunAsync(document, file.Path, document.Assets.Select(asset => AssetCatalog.Resolve(file, asset)),
            output, trusted, overwrite, Report, token, enterCommit);

        void Report(ExportEvent value)
        {
            switch (value.Kind)
            {
                case ExportEventKind.Progress:
                case ExportEventKind.Completed:
                    progress?.Report(value.Fraction);
                    break;
                case ExportEventKind.Spectrum:
                    spectrumProgress?.Report(new((SpectrumStage)value.Stage, value.Completed, value.Total));
                    break;
                case ExportEventKind.Decoder:
                case ExportEventKind.Encoder:
                    diagnostic?.Invoke(value);
                    break;
            }
        }
    }
}
