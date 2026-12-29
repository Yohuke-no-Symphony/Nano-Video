namespace NanoVideo.Mcp.Protocol;

public sealed record McpWindow(Guid WindowId, Guid? ProjectId, string? Name, string? Path, long Revision,
    Guid? TimelineId, bool HasUnsavedChanges, bool HasDraft, bool Closing, bool HasPendingRefresh);
