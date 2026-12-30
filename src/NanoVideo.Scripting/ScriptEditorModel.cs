using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace NanoVideo.Scripting;

/// <summary>Read-only semantic snapshot of the current C# draft. All positions refer to the source visible to the user.</summary>
public sealed class ScriptEditorModel
{
    private readonly SemanticModel model;
    private readonly string source;
    private readonly int offset;

    internal ScriptEditorModel(SemanticModel model, string source, int offset)
    {
        this.model = model;
        this.source = source;
        this.offset = offset;
    }

    /// <summary>Creates an editor semantic snapshot for a standalone file or legacy node snippet.</summary>
    public static ScriptEditorModel Create(string source, CancellationToken token = default)
    {
        var tree = CSharpSyntaxTree.ParseText(source, new(LanguageVersion.CSharp14), cancellationToken: token);
        var unit = tree.GetCompilationUnitRoot(token);
        if (unit.Usings.Count > 0 || unit.Members.Any(member => member is BaseTypeDeclarationSyntax
                or BaseNamespaceDeclarationSyntax or DelegateDeclarationSyntax))
        {
            var compilation = ScriptCompilation.Compiler.Create("NanoVideo.Editor", [tree]);
            return new(compilation.GetSemanticModel(tree), source, 0);
        }
        var script = new ScriptCompilation(source, token);
        return new(script.Model, source, script.PrefixLength);
    }

    /// <summary>Returns nonoverlapping highlight ranges in source order.</summary>
    public ScriptHighlight[] Highlight(CancellationToken token = default) =>
        ScriptHighlighter.Classify(model, offset, source.Length, token);

    /// <summary>Finds visible symbols for the reference, type or expression at the caret.</summary>
    public ScriptCompletion[] Complete(int caret, CancellationToken token = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(caret);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(caret, source.Length);
        var root = model.SyntaxTree.GetRoot(token);
        var position = offset + caret;
        if (caret > 0 && ScriptHighlighter.IsNonCode(root, position - 1))
        {
            return [];
        }
        var start = caret;
        while (start > 0 && SyntaxFacts.IsIdentifierPartCharacter(source[start - 1]))
        {
            start--;
        }
        var prefix = source[start..caret];
        var previous = start == 0 ? default : root.FindToken(offset + start - 1);
        var directive = previous.IsKind(SyntaxKind.SemicolonToken)
            ? null : previous.Parent?.FirstAncestorOrSelf<UsingDirectiveSyntax>();
        var namespacesOnly = directive is { Alias: null } && directive.StaticKeyword.IsKind(SyntaxKind.None);
        IEnumerable<ISymbol> symbols;
        var lookup = new Dictionary<string, string>(StringComparer.Ordinal);
        if (previous.IsKind(SyntaxKind.DotToken) || previous.IsKind(SyntaxKind.ColonColonToken))
        {
            symbols = Members(previous, position, token);
        }
        else if (directive is not null)
        {
            symbols = model.LookupNamespacesAndTypes(position);
        }
        else
        {
            symbols = model.LookupSymbols(position);
            foreach (var keyword in SyntaxFacts.GetReservedKeywordKinds().Concat(SyntaxFacts.GetContextualKeywordKinds()))
            {
                var name = SyntaxFacts.GetText(keyword);
                if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    lookup[name] = name;
                }
            }
        }
        foreach (var symbol in symbols)
        {
            token.ThrowIfCancellationRequested();
            if (namespacesOnly && symbol is not INamespaceSymbol || !symbol.CanBeReferencedByName)
            {
                continue;
            }
            var name = symbol.Name;
            if (symbol is INamedTypeSymbol && name.EndsWith("Attribute", StringComparison.Ordinal) &&
                previous.Parent?.FirstAncestorOrSelf<AttributeListSyntax>() is not null)
            {
                name = name[..^"Attribute".Length];
            }
            if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var signature = symbol.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            if (!lookup.TryAdd(name, signature) && symbol is IMethodSymbol)
            {
                lookup[name] += Environment.NewLine + signature;
            }
        }
        return lookup.OrderByDescending(pair => pair.Key.StartsWith(prefix, StringComparison.Ordinal))
            .ThenBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .Select(pair => new ScriptCompletion(pair.Key, pair.Value)).ToArray();
    }

    private IEnumerable<ISymbol> Members(SyntaxToken separator, int position, CancellationToken token)
    {
        var receiver = separator.Parent switch
        {
            QualifiedNameSyntax qualified => qualified.Left,
            AliasQualifiedNameSyntax alias => alias.Alias,
            MemberAccessExpressionSyntax access => access.Expression,
            _ => null
        };
        if (receiver is null)
        {
            return [];
        }
        var target = model.GetSymbolInfo(receiver, token).Symbol;
        if (target is INamespaceSymbol space)
        {
            return model.LookupNamespacesAndTypes(position, space);
        }
        if (target is INamedTypeSymbol type)
        {
            return separator.Parent is NameSyntax ? model.LookupNamespacesAndTypes(position, type)
                : model.LookupSymbols(position, type).Where(symbol => symbol.IsStatic || symbol is INamedTypeSymbol);
        }
        var instance = model.GetTypeInfo(receiver, token).Type;
        return instance is null ? [] : model.LookupSymbols(position, instance).Where(symbol => !symbol.IsStatic);
    }
}
