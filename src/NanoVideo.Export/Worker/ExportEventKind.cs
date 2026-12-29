namespace NanoVideo.Export.Worker;

/// <summary>导出进程发送的进度、后端与终态消息。</summary>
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
