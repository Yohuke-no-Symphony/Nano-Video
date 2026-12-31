namespace NanoVideo.Scripting;

public sealed record MenuItemSchema(Guid ScriptId, string TypeName, string Method, string Path,
    bool Validate, bool UsesCommand, int Priority, string? Shortcut);
