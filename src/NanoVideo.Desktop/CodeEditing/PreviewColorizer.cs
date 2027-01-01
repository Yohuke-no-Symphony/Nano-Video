using AvaloniaEdit.Highlighting;
using AvaloniaEdit.Rendering;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.CodeEditing;

// The bundled definitions use a light paper palette. Keep their lexical rules and the editor's colors.
internal sealed class PreviewColorizer(IHighlightingDefinition language) : HighlightingColorizer(language)
{
    protected override void ApplyColorToElement(VisualLineElement element, HighlightingColor color)
    {
        var brush = color.Name switch
        {
            "Comment" or "DocComment" or "BlockQuote" => CodeColorizer.Comment,
            "String" or "Char" or "AttributeValue" or "Code" => CodeColorizer.Value,
            "Number" or "NumberLiteral" => CodeColorizer.Number,
            "MethodCall" => CodeColorizer.Method,
            "AttributeName" or "FieldName" or "Link" => CodeColorizer.NamespaceName,
            "XmlTag" or "Heading" or "ReferenceTypeKeywords" or "ValueTypeKeywords" => CodeColorizer.TypeName,
            "Punctuation" or "StringInterpolation" or null => null,
            _ => CodeColorizer.Keyword
        };
        if (brush is not null)
        {
            element.TextRunProperties.SetForegroundBrush(brush);
        }
    }
}
