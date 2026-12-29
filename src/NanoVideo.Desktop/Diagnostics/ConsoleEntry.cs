using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Diagnostics;

internal sealed record ConsoleEntry(string Level, string Origin, string Message, string? Path = null,
    Guid? AssetId = null, Guid? TimelineId = null, Guid? GraphId = null, Guid? NodeId = null,
    Guid? TrackId = null, Guid? ClipId = null, Guid? EffectId = null, Guid? TransitionId = null,
    int Line = 0, int Column = 0, string Stack = "", long? Frame = null, DateTime? Time = null,
    int Count = 1)
{
    public bool Error => Level == "Error";
    public bool Warning => Level == "Warning";
    public string Icon => Warning || Error ? "Warning" : "About";
    public string Title => Count == 1 ? Message : $"×{Count}  {Message}";
    public string Location => Line > 0 ? $"{Path} ({Line},{Column})" : Path ?? "";
    public string Source => UiLanguage.Get("Console." + Origin);
    public string Details => string.Join(Environment.NewLine, new[]
    {
        string.Join(" · ", new[] { Time?.ToString("HH:mm:ss.fff"), Source, Location,
            Frame is { } frame ? UiLanguage.Format("Console.Frame", frame) : null }.Where(s => !string.IsNullOrEmpty(s))),
        Message, Stack
    }.Where(s => !string.IsNullOrEmpty(s)));
}
