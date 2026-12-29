using NanoVideo.Core.Projects;

namespace NanoVideo.Export.Worker;

/// <summary>单次导出的事件。后端事件可带有素材名和硬件回退原因。</summary>
public sealed record ExportEvent(Guid JobId, ExportEventKind Kind, double Fraction = 0,
    int Stage = 0, int Completed = 0, int Total = 0, string? Backend = null, string? Source = null,
    string? Message = null, long Bytes = 0, int Version = ExportRequest.PROTOCOL_VERSION,
    ScriptLog? Log = null, ExportReport? Report = null);
