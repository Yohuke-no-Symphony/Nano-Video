using NanoVideo.Application.Projects;
using NanoVideo.Export.Worker;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Playback;

internal static class VideoExport
{
    internal static Task RunAsync(ProjectFile snapshot, string output, CancellationToken token,
        IProgress<double>? progress = null, bool trusted = false, bool overwrite = false,
        IProgress<SpectrumProgress>? spectrumProgress = null, Action<ExportEvent>? diagnostic = null)
    {
        token.ThrowIfCancellationRequested();
        var file = TimelineFiles.Prepare(snapshot);
        var document = TimelineFiles.Capture(file.Document);
        return ExportClient.RunAsync(document, file.Path, document.Assets.Select(asset => AssetCatalog.Resolve(file, asset)),
            output, trusted, overwrite, Report, token);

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
