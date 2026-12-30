using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

/// <summary>Converts between standalone C# files and runtime members or legacy method bodies.</summary>
public static class ScriptFile
{
    public static string Wrap(string source, string kind, Guid id)
    {
        if (kind is not ("Code" or "Draw"))
        {
            throw new ArgumentException(LanguageCatalog.Get("ScriptFileKind"), nameof(kind));
        }
        // Reuse the compiler's imports, class and legacy method signatures. Separate namespaces avoid collisions between Node types.
        var script = new ScriptCompilation(source);
        var unit = script.Compilation.SyntaxTrees.Single().GetText();
        return $"namespace NanoVideo.Scripts.{kind}_{id:N};\n\n{unit}\n";
    }

    public static (string Source, string? Kind) Unwrap(string text)
    {
        var root = CSharpSyntaxTree.ParseText(text).GetCompilationUnitRoot();
        var space = root.Members.OfType<BaseNamespaceDeclarationSyntax>().FirstOrDefault();
        if (space is null && !root.Members.OfType<ClassDeclarationSyntax>().Any())
        {
            return (text, null);
        }
        if (root.Members.Count != 1 || (space?.Members ?? root.Members) is not [ClassDeclarationSyntax type])
        {
            throw new InvalidDataException(LanguageCatalog.Get("ScriptFileSingleClass"));
        }
        if (root.GetDiagnostics().FirstOrDefault(item => item.Severity == DiagnosticSeverity.Error) is { } error)
        {
            throw new InvalidDataException(error.ToString());
        }

        var kind = space?.Name.ToString() switch
        {
            string name when name.StartsWith("NanoVideo.Scripts.Draw_", StringComparison.Ordinal) => "Draw",
            string name when name.StartsWith("NanoVideo.Scripts.Code_", StringComparison.Ordinal) => "Code",
            _ => null
        };
        if (type.Members is [MethodDeclarationSyntax
            {
                Identifier.ValueText: "Evaluate", ParameterList.Parameters.Count: 2, Body: { } body
            } method] && method.Modifiers.Any(SyntaxKind.StaticKeyword))
        {
            return (Between(text, body.OpenBraceToken, body.CloseBraceToken), kind);
        }
        return (Between(text, type.OpenBraceToken, type.CloseBraceToken), kind);
    }

    private static string Between(string text, SyntaxToken open, SyntaxToken close)
    {
        var source = text.AsSpan(open.Span.End, close.SpanStart - open.Span.End);
        // Remove only the two line breaks added by the wrapper. Preserve user blank lines, indentation and multiline strings.
        if (source.StartsWith("\r\n"))
        {
            source = source[2..];
        }
        else if (source.StartsWith("\n"))
        {
            source = source[1..];
        }
        if (source.EndsWith("\r\n"))
        {
            source = source[..^2];
        }
        else if (source.EndsWith("\n"))
        {
            source = source[..^1];
        }
        return source.ToString();
    }
}
