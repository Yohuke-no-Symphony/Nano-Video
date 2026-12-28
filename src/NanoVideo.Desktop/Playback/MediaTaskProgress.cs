using NanoVideo.Application.Tasks;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Export.Worker;
using NanoVideo.Media;

namespace NanoVideo.Desktop.Playback;

// Report into the task synchronously so short stages cannot arrive after the worker finishes.
internal sealed class MediaTaskProgress(StudioTaskContext context) : IProgress<SpectrumProgress>, IProgress<double>
{
    private StudioTaskProgress current = new("PreparingExport");

    public void Report(SpectrumProgress value)
    {
        var stage = value.Stage switch
        {
            SpectrumStage.CheckingCache => "CheckingSpectrum",
            SpectrumStage.Waiting => "WaitingForSpectrum",
            SpectrumStage.Decoding => "DecodingStereo",
            SpectrumStage.Transforming => "ComputingSpectrum",
            SpectrumStage.Normalizing => "NormalizingSpectrum",
            SpectrumStage.Saving => "SavingSpectrum",
            _ => throw new ArgumentOutOfRangeException(nameof(value))
        };
        current = value.Stage == SpectrumStage.Transforming
            ? new(stage, value.CompletedFrames, value.TotalFrames, current.Detail)
            : new(stage, Detail: current.Detail);
        context.ReportProgress(current);
    }

    public void Report(double value)
    {
        current = new("ExportingVideo", value, 1, current.Detail);
        context.ReportProgress(current);
    }

    public void ReportBackend(ExportEvent value)
    {
        var label = UiLanguage.Get(value.Kind == ExportEventKind.Encoder ? "EncoderBackend" : "DecoderBackend");
        var line = BackendText(label, value.Backend!, value.Source, value.Message);
        current = current with { Detail = current.Detail is null ? line : current.Detail + Environment.NewLine + line };
        context.ReportProgress(current);
    }

    public static string BackendText(string operation, string backend, string? source, string? reason)
    {
        var name = source is null ? operation : $"{operation} · {source}";
        return string.IsNullOrEmpty(reason) ? $"{name}    {backend}" : $"{name}    {backend} ({reason})";
    }
}
