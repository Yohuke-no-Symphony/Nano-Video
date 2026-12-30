namespace NanoVideo.Desktop.Automation;

internal sealed record McpReference(Guid ObjectId, string Property, Guid SourceId, Guid? TimelineId = null,
    Guid? TrackId = null, Guid? ClipId = null, Guid? DefinitionId = null)
{
    public Guid[] InstancePath { get; init; } = [];
    public Guid? SourceTimelineId { get; init; } = TimelineId;
    public bool Suspended { get; init; }
    public Guid? OverrideId { get; init; }
}
