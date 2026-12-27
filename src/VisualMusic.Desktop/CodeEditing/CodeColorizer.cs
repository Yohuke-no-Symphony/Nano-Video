using System.Text.RegularExpressions;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using VisualMusic.Scripting;

namespace VisualMusic.Desktop.CodeEditing;

internal sealed class CodeColorizer : DocumentColorizingTransformer
{
    private static readonly Regex tokens = new(
        """//.*|"(?:\\.|[^"\\])*"|\b(?:if|else|for|foreach|new|return|public|private|static|void|var|bool|int|double|float[234]?|half[234]?|uniform|shader|get|set|true|false|FrameContext|DrawCommand|MathF?|Input|Output|Range)\b|\b(?:0[xX][0-9a-fA-F]+|[0-9]+(?:\.[0-9]+)?[fFdDuU]?)\b""",
        RegexOptions.NonBacktracking);
    private static readonly IBrush keyword = Brush.Parse("#B1A3F2");
    private static readonly IBrush value = Brush.Parse("#F3BC85");
    private static readonly IBrush type = Brush.Parse("#73D8C1");
    private static readonly IBrush comment = Brush.Parse("#88989A");
    private static readonly IBrush error = Brush.Parse("#FF948D");
    internal ScriptDiagnostic[] Diagnostics { get; set; } = [];

    protected override void ColorizeLine(DocumentLine line)
    {
        var text = CurrentContext.Document.GetText(line);
        foreach (Match token in tokens.Matches(text))
        {
            var first = token.Value[0];
            var brush = first == '/' ? comment : first == '"' || char.IsDigit(first) ? value : char.IsUpper(first) ? type : keyword;
            ChangeLinePart(line.Offset + token.Index, line.Offset + token.Index + token.Length,
                element => element.TextRunProperties.SetForegroundBrush(brush));
        }
        foreach (var diagnostic in Diagnostics.Where(item => item.Line == line.LineNumber))
        {
            if (text.Length == 0)
            {
                continue;
            }
            var start = Math.Clamp(diagnostic.Column - 1, 0, text.Length - 1);
            var end = start + 1;
            while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
            {
                end++;
            }
            ChangeLinePart(line.Offset + start, line.Offset + end, element =>
            {
                element.TextRunProperties.SetForegroundBrush(diagnostic.IsError ? error : value);
                element.TextRunProperties.SetTextDecorations(TextDecorations.Underline);
            });
        }
    }
}
