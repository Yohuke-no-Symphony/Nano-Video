namespace NanoVideo.Scripting;

public sealed record EditorWindowSchema(Guid ScriptId, string Id, string TypeName, string MenuPath, string Path, string? View);
