using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace NanoVideo.Scripting;

internal static class ScriptHighlighter
{
    internal static ScriptHighlight[] Classify(SemanticModel model, int offset, int length, CancellationToken token)
    {
        var root = model.SyntaxTree.GetRoot(token);
        var visible = new TextSpan(offset, length);
        var result = new List<ScriptHighlight>();
        var unused = root.DescendantNodes().OfType<UsingDirectiveSyntax>().Any(item => visible.Contains(item.Span))
            ? model.GetDiagnostics(cancellationToken: token).Where(item => item.Id == "CS8019")
                .Select(item => item.Location.SourceSpan).ToDictionary(span => span.Start)
            : [];
        var skipUntil = offset;

        void Add(TextSpan span, ScriptHighlightKind kind)
        {
            if (span.Start >= skipUntil && !span.IsEmpty && visible.Contains(span))
            {
                result.Add(new(span.Start - offset, span.Length, kind));
                skipUntil = span.End;
            }
        }

        void AddTrivia(SyntaxTriviaList trivia)
        {
            foreach (var item in trivia)
            {
                if (IsComment(item))
                {
                    Add(item.FullSpan, ScriptHighlightKind.Comment);
                }
            }
        }

        foreach (var item in root.DescendantTokens(visible))
        {
            token.ThrowIfCancellationRequested();
            AddTrivia(item.LeadingTrivia);
            if (unused.TryGetValue(item.SpanStart, out var import))
            {
                Add(import, ScriptHighlightKind.UnusedImport);
            }
            else if (item.SpanStart >= skipUntil && !item.IsMissing && Kind(model, item, token) is { } kind)
            {
                Add(item.Span, kind);
            }
            AddTrivia(item.TrailingTrivia);
        }
        return result.ToArray();
    }

    internal static bool IsNonCode(SyntaxNode root, int position)
    {
        if (IsComment(root.FindTrivia(position)))
        {
            return true;
        }
        var item = root.FindToken(position);
        return item.Span.Contains(position) && IsLiteral(item);
    }

    private static bool IsComment(SyntaxTrivia item) => item.Kind() is SyntaxKind.SingleLineCommentTrivia
        or SyntaxKind.MultiLineCommentTrivia or SyntaxKind.SingleLineDocumentationCommentTrivia
        or SyntaxKind.MultiLineDocumentationCommentTrivia or SyntaxKind.DisabledTextTrivia;

    private static bool IsLiteral(SyntaxToken item) => item.Kind() is SyntaxKind.NumericLiteralToken
        or SyntaxKind.CharacterLiteralToken or SyntaxKind.StringLiteralToken or SyntaxKind.Utf8StringLiteralToken
        or SyntaxKind.SingleLineRawStringLiteralToken or SyntaxKind.MultiLineRawStringLiteralToken
        or SyntaxKind.Utf8SingleLineRawStringLiteralToken or SyntaxKind.Utf8MultiLineRawStringLiteralToken
        or SyntaxKind.InterpolatedStringTextToken or SyntaxKind.InterpolatedStringStartToken
        or SyntaxKind.InterpolatedVerbatimStringStartToken or SyntaxKind.InterpolatedStringEndToken
        or SyntaxKind.InterpolatedSingleLineRawStringStartToken or SyntaxKind.InterpolatedMultiLineRawStringStartToken
        or SyntaxKind.InterpolatedRawStringEndToken;

    private static ScriptHighlightKind? Kind(SemanticModel model, SyntaxToken item, CancellationToken token)
    {
        if (SyntaxFacts.IsKeywordKind(item.Kind()))
        {
            return ScriptHighlightKind.Keyword;
        }
        if (IsLiteral(item))
        {
            return item.IsKind(SyntaxKind.NumericLiteralToken) ? ScriptHighlightKind.Number : ScriptHighlightKind.Literal;
        }
        if (!item.IsKind(SyntaxKind.IdentifierToken))
        {
            return null;
        }
        if (item.Parent is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax or TypeParameterSyntax
            or ConstructorDeclarationSyntax or DestructorDeclarationSyntax)
        {
            return ScriptHighlightKind.Type;
        }
        if (item.Parent is MethodDeclarationSyntax or LocalFunctionStatementSyntax)
        {
            return ScriptHighlightKind.Method;
        }
        if (item.Parent is not SimpleNameSyntax name)
        {
            return null;
        }
        if (name.IsVar && model.GetAliasInfo(name, token) is null)
        {
            return ScriptHighlightKind.Keyword;
        }
        return model.GetSymbolInfo(name, token).Symbol switch
        {
            INamespaceSymbol => ScriptHighlightKind.Namespace,
            ITypeSymbol or IMethodSymbol { MethodKind: MethodKind.Constructor } => ScriptHighlightKind.Type,
            IMethodSymbol => ScriptHighlightKind.Method,
            _ => null
        };
    }
}
