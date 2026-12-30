namespace NanoVideo.Export.Worker;

/// <summary>Progress, backend and completion messages from the export worker.</summary>
public enum ExportEventKind
{
    Progress,
    Spectrum,
    Decoder,
    Encoder,
    Completed,
    Failed,
    ScriptLog
}
