namespace NanoVideo.Export.Worker;

/// <summary>Monotonic timestamps from freezing a project and dispatching its queued export.</summary>
public readonly record struct ExportPreparation(long Started, long Frozen, long Dequeued, bool? ScriptCacheHit,
    object? Freeze = null);
