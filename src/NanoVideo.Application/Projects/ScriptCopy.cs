using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ScriptCopy
{
    private static readonly Regex copyScope = new(
        @"\A\s*namespace\s+(Copy[0-9a-f]{32})\s*\{", RegexOptions.NonBacktracking);

    internal static string Scope(ScriptAsset script) => copyScope.Match(script.Source).Groups[1].Value;

    /// <summary>只返回副本中需要更新的源码，以原脚本 ID 索引。调用方随后隔离副本的命名空间。</summary>
    public static IReadOnlyDictionary<Guid, string> RemapResources(ProjectDocument document,
        IReadOnlyDictionary<Guid, Guid> copies) => RemapResources(document, copies, default);

    public static IReadOnlyDictionary<Guid, string> RemapResources(ProjectDocument document,
        IReadOnlyDictionary<Guid, Guid> copies, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (document.Scripts.Length == 0 || copies.Count == 0)
        {
            return new Dictionary<Guid, string>();
        }
        var remapped = copies.Where(pair => pair.Value != Guid.Empty && pair.Value != pair.Key)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        var selected = document.Scripts.Where(s => !s.Missing && s.Kind != "Shader" && remapped.ContainsKey(s.Id)).ToArray();
        var owners = selected.Where(s => s.Kind == "Draw" || s.Ports.Any(p => p.IsOutput && p.Type == "Layer") ||
            s.Source.Contains("@resource", StringComparison.Ordinal) || s.Source.Contains("DrawCommand", StringComparison.Ordinal))
            .Select(s => s.Id).ToHashSet();
        if (owners.Count == 0 || remapped.Count == selected.Length)
        {
            return new Dictionary<Guid, string>();
        }
        var scopes = selected.Select(Scope).ToHashSet();
        var scripts = document.Scripts.Where(s => !s.Missing && s.Kind != "Shader" && (remapped.ContainsKey(s.Id) ||
            !s.IsNode && !ScriptClassSource.IsGenerated(s.Source) && scopes.Contains(Scope(s)))).ToArray();
        return VersionDrawResources.Remap(scripts, owners, remapped, token);
    }

    public static ScriptAsset Isolate(ScriptAsset script, string scope)
    {
        if (script.Kind == "Shader" || !ScriptAsset.IsFullSource(script.Source))
        {
            return script;
        }
        var tree = CSharpSyntaxTree.ParseText(script.Source, new(LanguageVersion.CSharp14));
        var root = tree.GetCompilationUnitRoot();
        var edits = new List<TextChange>();
        var declaration = root.Members.OfType<FileScopedNamespaceDeclarationSyntax>().FirstOrDefault();
        if (declaration is not null)
        {
            edits.Add(new(declaration.SemicolonToken.Span, "\n{"));
        }
        // Copy… 内的 NanoVideo.ProjectScripts 会遮蔽全局 NanoVideo.Core / Scripting。
        // 只限定宿主 API，保留用户命名空间以便同组复制的辅助类仍能互相引用。
        foreach (var name in root.DescendantNodes().OfType<QualifiedNameSyntax>())
        {
            if (name.Left is IdentifierNameSyntax { Identifier.ValueText: "NanoVideo" } &&
                name.Right.Identifier.ValueText is "Core" or "Scripting" &&
                !name.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Any(ns => ns.Name.Span.Contains(name.Span)))
            {
                edits.Add(new(new(name.SpanStart, 0), "global::"));
            }
        }
        var source = tree.GetText().WithChanges(edits.OrderBy(edit => edit.Span.Start)).ToString();
        if (declaration is not null)
        {
            source += "\n}";
        }
        return script with
        {
            Source = $"namespace {scope}\n{{\n{source}\n}}",
            TypeName = script.TypeName is { } type ? $"{scope}.{type}" : null
        };
    }
}
