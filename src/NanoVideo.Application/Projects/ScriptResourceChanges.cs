using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal sealed class ScriptResourceChanges(IReadOnlyDictionary<Guid, Guid> copies, string? scope, bool independent,
    IReadOnlyDictionary<string, string>? paths = null)
{
    private readonly Dictionary<SyntaxTree, ScriptAsset> scripts = [];
    private readonly Dictionary<SyntaxTree, Dictionary<TextSpan, string>> changes = [];

    internal bool Selected(SyntaxTree tree) => scripts.ContainsKey(tree);

    internal HashSet<string> ModifiedScopes() => changes.Keys.Select(tree => ScriptCopy.Scope(scripts[tree])).ToHashSet();

    internal void Qualify(ScriptAsset[] sources, SyntaxTree[] trees, CSharpCompilation compilation, CancellationToken token)
    {
        if (scope is not null)
        {
            ScriptBindings.Qualify(sources, trees, compilation, this, scope, independent, token);
        }
    }

    internal void Prefix(SyntaxTree tree, int start, string text) => Replace(tree, new(start, 0), text);

    internal void Bind(ScriptAsset[] sources, SyntaxTree[] trees)
    {
        for (var i = 0; i < sources.Length; i++)
        {
            if (copies.ContainsKey(sources[i].Id))
            {
                scripts.Add(trees[i], sources[i]);
            }
        }
    }

    internal void RecordPath(SyntaxTree tree, TextSpan span, string path)
    {
        if (Selected(tree) && paths is not null && paths.TryGetValue(path, out var next) && next != path)
        {
            Replace(tree, span, SymbolDisplay.FormatLiteral(next, quote: true));
        }
    }

    internal void RecordFolder(SyntaxTree tree, TextSpan span, string path, bool quoted)
    {
        if (!Selected(tree) || paths is null)
        {
            return;
        }
        // Transfer a folder declaration only when all copied items share one destination subtree.
        var root = path.TrimEnd('/');
        string? destination = null;
        foreach (var (source, target) in paths)
        {
            if (!source.StartsWith(root + "/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            var folder = target;
            for (var i = root.Length; i < source.Length; i++)
            {
                if (source[i] == '/')
                {
                    if (folder.LastIndexOf('/') is not > 0)
                    {
                        return;
                    }
                    folder = folder[..folder.LastIndexOf('/')];
                }
            }
            if (destination is not null && destination != folder)
            {
                return;
            }
            destination = folder;
        }
        if (destination is not null && destination != root)
        {
            Replace(tree, span, quoted ? SymbolDisplay.FormatLiteral(destination, quote: true) : destination);
        }
    }

    internal void Record(SyntaxTree tree, int start, string token, ReadOnlySpan<char> literal, Guid id)
    {
        if (!scripts.ContainsKey(tree) || !copies.TryGetValue(id, out var replacement) ||
            replacement == id || replacement == Guid.Empty)
        {
            return;
        }
        var offset = token.AsSpan().IndexOf(literal, StringComparison.Ordinal);
        if (offset < 0)
        {
            return;
        }
        var format = literal[0] switch
        {
            '(' => "P",
            '{' => literal.Contains(',') ? "X" : "B",
            _ => literal.Length == 32 ? "N" : "D"
        };
        var next = replacement.ToString(format);
        if (literal.ContainsAnyInRange('A', 'F') && !literal.ContainsAnyInRange('a', 'f'))
        {
            next = next.ToUpperInvariant();
        }
        Replace(tree, new(start + offset, literal.Length), next);
    }

    private void Replace(SyntaxTree tree, TextSpan span, string text)
    {
        if (!changes.TryGetValue(tree, out var edits))
        {
            changes[tree] = edits = [];
        }
        edits[span] = text;
    }

    internal IReadOnlyDictionary<Guid, string> Apply()
    {
        var result = new Dictionary<Guid, string>();
        foreach (var (tree, edits) in changes)
        {
            var script = scripts[tree];
            var source = SourceText.From(script.Source);
            var parsed = tree.GetText();
            var origin = 0;
            var firstLine = 0;
            if (!source.ContentEquals(parsed))
            {
                // ScriptClassSource wraps legacy snippets in a class and adds one indent level. Map only matches back to the original snippet.
                var body = script.Source.Replace("\n", "\n    ");
                origin = parsed.ToString().LastIndexOf(body, StringComparison.Ordinal);
                if (origin < 0)
                {
                    continue;
                }
                firstLine = parsed.Lines.GetLinePosition(origin).Line;
            }
            var replacements = new List<TextChange>();
            foreach (var (span, replacement) in edits.OrderBy(edit => edit.Key.Start))
            {
                var indent = origin == 0 ? 0 : (parsed.Lines.GetLinePosition(span.Start).Line - firstLine) * 4;
                var start = span.Start - origin - indent;
                if (start >= 0 && start + span.Length <= source.Length &&
                    script.Source.AsSpan(start, span.Length).SequenceEqual(parsed.ToString(span)))
                {
                    replacements.Add(new(new(start, span.Length), replacement));
                }
            }
            if (replacements.Count > 0)
            {
                result.Add(script.Id, source.WithChanges(replacements).ToString());
            }
        }
        return result;
    }
}
