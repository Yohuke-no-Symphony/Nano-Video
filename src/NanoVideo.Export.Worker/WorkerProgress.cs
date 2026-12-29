using NanoVideo.Core.Projects;
using System.Text.Json;
using NanoVideo.Media;

namespace NanoVideo.Export.Worker;

internal sealed class WorkerProgress(Guid jobId) : IProgress<double>, IProgress<SpectrumProgress>
{
    private int last = -1;

    public void Report(double value)
    {
        var step = (int)(value * 1000);
        if (value >= 0 && value < 1 && step > last)
        {
            last = step;
            Send(new(jobId, ExportEventKind.Progress, value));
        }
    }

    public void Report(SpectrumProgress value) =>
        Send(new(jobId, ExportEventKind.Spectrum, Stage: (int)value.Stage,
            Completed: value.CompletedFrames, Total: value.TotalFrames));

    internal void Encoder(string name, string? reason) =>
        Send(new(jobId, ExportEventKind.Encoder, Backend: name, Message: reason));

    internal void Decoder(string source, string name, string? reason) =>
        Send(new(jobId, ExportEventKind.Decoder, Backend: name, Source: source, Message: reason));

    internal void ScriptLogged(ScriptLog log) => Send(new(jobId, ExportEventKind.ScriptLog, Log: log));

    internal void Complete(long bytes, ExportReport report) =>
        Send(new(jobId, ExportEventKind.Completed, 1, Bytes: bytes, Report: report));

    internal void Fail(string message) => Send(new(jobId, ExportEventKind.Failed, Message: message));

    private static void Send(ExportEvent value) => Console.WriteLine(JsonSerializer.Serialize(value));
}
