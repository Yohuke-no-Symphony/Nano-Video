namespace VisualMusic.Scripting;

/// <summary>以当前编辑器文本的 UTF-16 偏移表示的着色范围。</summary>
public readonly record struct ScriptHighlight(int Start, int Length, ScriptHighlightKind Kind);
