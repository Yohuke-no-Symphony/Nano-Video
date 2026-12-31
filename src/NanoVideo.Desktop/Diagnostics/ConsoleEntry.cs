using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Diagnostics;

internal sealed record ConsoleEntry(string Level, string Origin, string Message, string? Path = null,
    Guid? AssetId = null, Guid? TimelineId = null, Guid? GraphId = null, Guid? NodeId = null,
    Guid? TrackId = null, Guid? ClipId = null, Guid? EffectId = null, Guid? TransitionId = null,
    int Line = 0, int Column = 0, string Stack = "", long? Frame = null, DateTime? Time = null,
    int Count = 1, Guid? ComponentId = null, Guid? ObjectId = null, string? InstancePath = null,
    string? Compilation = null, bool Fallback = false, Guid? TaskId = null, string? ProjectName = null, int? WorkerProcessId = null)
{
    public bool Error => Level == "Error";
    public bool Warning => Level == "Warning";
    public string Icon => Error ? "CloseCircle" : Warning ? "Alert" : "Information";
    public string Title => Count == 1 ? Message : $"×{Count}  {Message}";
    public string Location => Line > 0 ? $"{Path} ({Line},{Column})" : Path ?? "";
    public string Source => UiLanguage.Get("Console." + Origin);
    public string Details => string.Join(Environment.NewLine, new[]
    {
        string.Join(" · ", new[] { Time?.ToString("HH:mm:ss.fff"), Source, Location,
            Frame is { } frame ? UiLanguage.Format("Console.Frame", frame) : null }.Where(s => !string.IsNullOrEmpty(s))),
        string.Join(" · ", new[] { ProjectName, Fallback ? UiLanguage.Get("Console.Fallback") : null,
            Compilation is { Length: > 0 } build ? UiLanguage.Format("Console.Compilation", build[..Math.Min(10, build.Length)]) : null,
            WorkerProcessId is { } pid ? $"PID {pid}" : null,
            TaskId is { } task ? UiLanguage.Format("Console.Job", task.ToString("N")[..8]) : null }
            .Where(part => !string.IsNullOrEmpty(part))),
        InstancePath is null ? null : UiLanguage.Format("Console.Instance", InstancePath),
        ComponentId is { } component ? UiLanguage.Format("Console.Component", component) : null,
        Message, Stack
    }.Where(s => !string.IsNullOrEmpty(s)));
}
