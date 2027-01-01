using System.Text.RegularExpressions;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using NanoVideo.Scripting;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.CodeEditing;

internal sealed class CodeColorizer : DocumentColorizingTransformer
{
    private static readonly Regex shaderTokens = new(
        """//.*|"(?:\\.|[^"\\])*"|\b(?:if|else|for|while|do|break|continue|return|const|struct|void|bool|u?int[234]?|float[234]?(?:x[234])?|half[234]?|cbuffer|register|static|inout|out|Texture2D|RWTexture2D|SamplerState|StructuredBuffer|RWStructuredBuffer|numthreads|SV_\\w+|TEXCOORD\\d*|Sample|Load|lerp|saturate|include|define|true|false)\b|\b(?:0[xX][0-9a-fA-F]+|[0-9]+(?:\.[0-9]+)?[fFdDuU]?)\b""",
        RegexOptions.NonBacktracking);
    internal static IBrush Keyword => WorkbenchTheme.Brush("WorkbenchKeyword");
    internal static IBrush Value => WorkbenchTheme.Brush("WorkbenchCodeString");
    internal static IBrush NamespaceName => WorkbenchTheme.Brush("WorkbenchNamespace");
    internal static IBrush Comment => WorkbenchTheme.Brush("WorkbenchComment");
    private static IBrush ErrorBrush => WorkbenchTheme.Brush("WorkbenchError");
    internal static IBrush Number => WorkbenchTheme.Brush("WorkbenchNumber");
    internal static IBrush Method => WorkbenchTheme.Brush("WorkbenchMethod");
    internal static IBrush TypeName => WorkbenchTheme.Brush("WorkbenchType");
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
                var brush = first == '/' ? Comment : first == '"' ? Value : char.IsDigit(first) ? Number : Keyword;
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
                element.TextRunProperties.SetForegroundBrush(diagnostic.IsError ? ErrorBrush : CodeUi.Warning);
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
                ScriptHighlightKind.Type => TypeName,
                ScriptHighlightKind.Number => Number,
                ScriptHighlightKind.Method => Method,
                ScriptHighlightKind.UnusedImport or ScriptHighlightKind.Comment => Comment,
                _ => CodeUi.Text
            };
            ChangeLinePart(Math.Max(line.Offset, span.Start), Math.Min(line.EndOffset, span.Start + span.Length),
                element => element.TextRunProperties.SetForegroundBrush(brush));
        }
    }
}
