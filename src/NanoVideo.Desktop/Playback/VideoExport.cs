using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Export.Worker;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Playback;

internal static class VideoExport
{
    internal static StudioTask CreateTask(ProjectFile snapshot, string output, bool trusted, bool overwrite, Guid? scopeId = null,
        Action<ScriptLog>? scriptLogged = null)
    {
        return new("VideoExport", context =>
        {
            context.ReportProgress(new("PreparingExport"));
            var progress = new MediaTaskProgress(context);
            var token = context.CancellationToken;
            return Task.Run(() => RunAsync(snapshot, output, token, progress, trusted, overwrite,
                progress, progress.ReportBackend, context.EnterCommit, scriptLogged), token);
        }, $"{snapshot.Document.Name} · {Path.GetFileName(output)}")
        {
            ScopeId = scopeId, Resources = [StudioTaskScope.FileResource(output)]
        };
    }

    internal static Task RunAsync(ProjectFile snapshot, string output, CancellationToken token,
        IProgress<double>? progress = null, bool trusted = false, bool overwrite = false,
        IProgress<SpectrumProgress>? spectrumProgress = null, Action<ExportEvent>? diagnostic = null,
        Action? enterCommit = null, Action<ScriptLog>? scriptLogged = null)
    {
        token.ThrowIfCancellationRequested();
        var file = TimelineFiles.Prepare(snapshot);
        var document = TimelineFiles.Capture(file.Document);
        var fonts = document.Resources.Where(r => !r.Missing && r.Extension is ".ttf" or ".otf" or ".ttc" &&
                ResourceReferences.IsReferenced(document, r.Id))
            .ToDictionary(r => r.Id, r => AssetDisk.Resolve(file.DirectoryPath, r.Path));
        var inputs = document.Assets.Select(asset => AssetCatalog.Resolve(file, asset)).Concat(fonts.Values);
        return ExportClient.RunAsync(document, file.Path, inputs, output, trusted, overwrite, Report, token, enterCommit, fonts);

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
