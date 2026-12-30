using NanoVideo.Core.Projects;

namespace NanoVideo.Export.Worker;

/// <summary>An event from one export. Backend events can include an asset name and the reason for hardware fallback.</summary>
public sealed record ExportEvent(Guid JobId, ExportEventKind Kind, double Fraction = 0,
    int Stage = 0, int Completed = 0, int Total = 0, string? Backend = null, string? Source = null,
    string? Message = null, long Bytes = 0, int Version = ExportRequest.PROTOCOL_VERSION,
    ScriptLog? Log = null, ExportReport? Report = null);
