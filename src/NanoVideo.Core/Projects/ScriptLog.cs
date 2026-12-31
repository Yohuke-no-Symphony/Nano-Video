namespace NanoVideo.Core.Projects;

public sealed record ScriptLog(string Level, string Message, string? Path, int Line, int Column,
    string StackTrace, Guid? ScriptId, Guid? GraphId = null, Guid? NodeId = null, long FrameIndex = 0,
    Guid? EffectId = null, Guid? TimelineId = null, Guid? ComponentId = null, Guid? ObjectId = null)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? ImportProgress { get; init; }
    public string? InstancePath { get; init; }
    public string? Compilation { get; init; }
    public int? WorkerProcessId { get; init; }
}
