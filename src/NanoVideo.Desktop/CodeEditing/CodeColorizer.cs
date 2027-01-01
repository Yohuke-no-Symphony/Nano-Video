using System.Text.RegularExpressions;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.CodeEditing;

internal sealed class CodeColorizer : DocumentColorizingTransformer
{
    private static readonly Regex shaderTokens = new(
        """//.*|"(?:\\.|[^"\\])*"|\b(?:if|else|for|while|do|break|continue|return|const|struct|void|bool|u?int[234]?|float[234]?(?:x[234])?|half[234]?|cbuffer|register|static|inout|out|Texture2D|RWTexture2D|SamplerState|StructuredBuffer|RWStructuredBuffer|numthreads|SV_\\w+|TEXCOORD\\d*|Sample|Load|lerp|saturate|include|define|true|false)\b|\b(?:0[xX][0-9a-fA-F]+|[0-9]+(?:\.[0-9]+)?[fFdDuU]?)\b""",
        RegexOptions.NonBacktracking);
    internal static readonly IBrush Keyword = Brush.Parse("#B1A3F2");
    internal static readonly IBrush Value = Brush.Parse("#F3BC85");
    internal static readonly IBrush NamespaceName = Brush.Parse("#94C8F0");
    internal static readonly IBrush Comment = Brush.Parse("#88989A");
    private static readonly IBrush error = Brush.Parse("#FF948D");
    internal ScriptDiagnostic[] Diagnostics { get; set; } = [];
    internal ScriptHighlight[] Highlights { get; set; } = [];
    internal bool IsShader { get; set; }

    protected override void ColorizeLine(DocumentLine line)
    {
        if (line.Length == 0)
        {
            return;
        }
        if (IsShader)
        {
            foreach (Match token in shaderTokens.Matches(CurrentContext.Document.GetText(line)))
            {
                var first = token.Value[0];
                var brush = first == '/' ? Comment : first == '"' || char.IsDigit(first) ? Value : Keyword;
                ChangeLinePart(line.Offset + token.Index, line.Offset + token.Index + token.Length,
                    element => element.TextRunProperties.SetForegroundBrush(brush));
            }
        }
        else
        {
            ColorizeCSharp(line);
        }
        foreach (var diagnostic in Diagnostics)
        {
            if (diagnostic.Line != line.LineNumber)
            {
                continue;
            }
            var start = Math.Clamp(diagnostic.Column - 1, 0, line.Length - 1);
            var end = Math.Min(line.Length, start + Math.Max(1, diagnostic.Length));
            ChangeLinePart(line.Offset + start, line.Offset + end, element =>
            {
                element.TextRunProperties.SetForegroundBrush(diagnostic.IsError ? error : Value);
                element.TextRunProperties.SetTextDecorations(TextDecorations.Underline);
            });
        }
    }

    private void ColorizeCSharp(DocumentLine line)
    {
        var first = 0;
        var last = Highlights.Length;
        while (first < last)
        {
            var middle = first + (last - first) / 2;
            var span = Highlights[middle];
            if (span.Start + span.Length <= line.Offset)
            {
                first = middle + 1;
            }
            else
            {
                last = middle;
            }
        }
        for (var index = first; index < Highlights.Length && Highlights[index].Start < line.EndOffset; index++)
        {
            var span = Highlights[index];
            var brush = span.Kind switch
            {
                ScriptHighlightKind.Keyword => Keyword,
                ScriptHighlightKind.Literal => Value,
                ScriptHighlightKind.Namespace => NamespaceName,
                ScriptHighlightKind.Type => CodeUi.Accent,
                ScriptHighlightKind.UnusedImport or ScriptHighlightKind.Comment => Comment,
                _ => CodeUi.Text
            };
            ChangeLinePart(Math.Max(line.Offset, span.Start), Math.Min(line.EndOffset, span.Start + span.Length),
                element => element.TextRunProperties.SetForegroundBrush(brush));
        }
    }
}
