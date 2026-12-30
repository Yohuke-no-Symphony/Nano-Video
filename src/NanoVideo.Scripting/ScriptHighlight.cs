namespace NanoVideo.Scripting;

/// <summary>Syntax highlighting range in UTF-16 offsets within the current editor text.</summary>
public readonly record struct ScriptHighlight(int Start, int Length, ScriptHighlightKind Kind);
