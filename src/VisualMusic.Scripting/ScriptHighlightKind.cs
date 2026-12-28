namespace VisualMusic.Scripting;

/// <summary>脚本编辑器可区分的 C# 源码类别。</summary>
public enum ScriptHighlightKind
{
    Keyword,
    Namespace,
    Type,
    Literal,
    Comment,
    UnusedImport
}
