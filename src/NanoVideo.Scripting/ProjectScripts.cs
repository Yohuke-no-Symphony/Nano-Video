using System.Text;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>一个工程的一次静态编译结果。只有工作进程会加载生成的程序集。</summary>
public sealed class ProjectScripts
{
    private readonly Dictionary<Guid, ScriptAnalysis> analyses = [];
    private readonly List<ScriptDiagnostic> diagnostics = [];
    private readonly Dictionary<Guid, SyntaxTree> files = [];
    private readonly CSharpCompilation compilation;

    internal ScriptArtifact Artifact { get; }
    public string CacheKey => Artifact.Build.Key;
    public bool FromCache { get; }

    public ScriptAsset[] Scripts { get; }
    public ScriptDiagnostic[] Diagnostics => diagnostics.ToArray();
    public bool Success => !diagnostics.Any(item => item.IsError);
    public string Message => string.Join("\n", diagnostics.Where(item => item.IsError)
        .Select(item => $"{item.FilePath} ({item.Line},{item.Column}) {item.Id} {item.Message}"));

    public ScriptAnalysis Analysis(Guid id)
    {
        return analyses.TryGetValue(id, out var value) ? value :
            new([], [ScriptDiagnostic.Localized("VM2005", "ScriptMenuRequired", 1, 1, true)], false);
    }

    public static ProjectScripts Compile(IEnumerable<ScriptAsset> scripts, CancellationToken token = default) =>
        new(scripts.ToArray(), token);

    /// <summary>用当前草稿替换工程中的对应语法树，不更改已编译的版本。</summary>
    public ScriptEditorModel GetEditorModel(Guid id, string source, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!files.TryGetValue(id, out var tree))
        {
            return ScriptEditorModel.Create(source, token);
        }
        var compilation = this.compilation;
        if (tree.GetText(token).ToString() != source)
        {
            var draft = tree.WithChangedText(SourceText.From(source));
            compilation = compilation.ReplaceSyntaxTree(tree, draft);
            tree = draft;
        }
        return new(compilation.GetSemanticModel(tree), source, 0);
    }

    private ProjectScripts(ScriptAsset[] scripts, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Scripts = scripts;
        var sources = ScriptClassSource.UpgradeForProject(scripts);
        for (var index = 0; index < scripts.Length; index++)
        {
            var asset = scripts[index];
            if (asset.Kind == "Shader")
            {
                continue;
            }
            var path = asset.Path ?? $"{asset.Label}.cs";
            if (asset.Missing)
            {
                diagnostics.Add(ScriptDiagnostic.Localized("VM2006", "ScriptProjectFileMissing", 1, 1, true) with
                {
                    ScriptId = asset.Id, FilePath = path
                });
                continue;
            }
            var tree = CSharpSyntaxTree.ParseText(sources[index], new(LanguageVersion.CSharp14),
                path, Encoding.UTF8, cancellationToken: token);
            files.Add(asset.Id, tree);
        }
        compilation = CSharpCompilation.Create("NanoVideo.Project", files.Values, ScriptCompilation.References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug, deterministic: true));
        var key = ScriptCache.Key(scripts, sources);
        if (files.Count == 0)
        {
            Artifact = new(new(key, [], Diagnostics), [], []);
            return;
        }
        if (Success && ScriptCache.Read(key) is { } cached)
        {
            Artifact = cached;
            FromCache = true;
            diagnostics.AddRange(cached.Build.Diagnostics);
            for (var i = 0; i < Scripts.Length; i++)
            {
                var asset = Scripts[i];
                if (cached.Build.Files.TryGetValue(asset.Id, out var entry))
                {
                    if (entry.Analysis is { } analysis)
                    {
                        analyses.Add(asset.Id, analysis);
                    }
                    Scripts[i] = asset with
                    {
                        TypeName = entry.TypeName, MenuPath = entry.MenuPath,
                        Ports = entry.Analysis?.Ports.Select(p => p.ToNodePort()).ToArray() ?? []
                    };
                }
            }
            return;
        }

        var scriptIds = files.ToDictionary(pair => pair.Value, pair => pair.Key);
        using var image = new MemoryStream();
        using var symbols = new MemoryStream();
        var emitted = compilation.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb),
            cancellationToken: token);
        foreach (var error in emitted.Diagnostics.Where(item =>
                     item.Severity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error))
        {
            var location = error.Location.GetLineSpan();
            diagnostics.Add(new(error.Id, error.GetMessage(), location.StartLinePosition.Line + 1,
                location.StartLinePosition.Character + 1, error.Severity == DiagnosticSeverity.Error)
            {
                ScriptId = error.Location.SourceTree is { } tree ? scriptIds[tree] : null,
                FilePath = location.Path, Length = Math.Max(1, error.Location.SourceSpan.Length)
            });
        }
        for (var index = 0; index < scripts.Length; index++)
        {
            var asset = scripts[index];
            if (!files.TryGetValue(asset.Id, out var tree))
            {
                continue;
            }
            var model = compilation.GetSemanticModel(tree);
            string? menu = null;
            string? typeName = null;
            foreach (var declaration in tree.GetRoot(token).DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var symbol = model.GetDeclaredSymbol(declaration, token);
                var marker = symbol?.GetAttributes().FirstOrDefault(item =>
                    item.AttributeClass?.ToDisplayString() == typeof(NodeMenuAttribute).FullName);
                if (symbol is null || marker is null || marker.ApplicationSyntaxReference?.SyntaxTree != tree)
                {
                    continue;
                }
                var path = marker.ConstructorArguments.FirstOrDefault().Value as string;
                if (menu is not null || symbol.IsAbstract || symbol.IsGenericType || symbol.ContainingType is not null ||
                    !symbol.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public) ||
                    string.IsNullOrWhiteSpace(path) || path.Split('/').Any(string.IsNullOrWhiteSpace))
                {
                    var point = declaration.Identifier.GetLocation().GetLineSpan().StartLinePosition;
                    diagnostics.Add(ScriptDiagnostic.Localized("VM2005", "ScriptMenuClass",
                        point.Line + 1, point.Character + 1, true) with
                    {
                        ScriptId = asset.Id, FilePath = tree.FilePath, Length = declaration.Identifier.Span.Length
                    });
                    continue;
                }
                menu = string.Join('/', path.Split('/').Select(value => value.Trim()));
                typeName = symbol.ToDisplayString();
                var node = new ScriptCompilation(compilation, declaration);
                var result = node.Analyze([], token);
                analyses[asset.Id] = result;
                diagnostics.AddRange(result.Diagnostics.Select(issue => issue with { ScriptId = asset.Id, FilePath = tree.FilePath }));
            }
            var ports = analyses.TryGetValue(asset.Id, out var item) ? item.Ports.Select(p => p.ToNodePort()).ToArray() : [];
            Scripts[index] = asset with { MenuPath = menu, TypeName = typeName, Ports = ports };
        }
        var entries = new Dictionary<Guid, ScriptEntry>();
        for (var index = 0; index < scripts.Length; index++)
        {
            var asset = Scripts[index];
            if (asset.Kind != "Shader")
            {
                var wrapped = sources[index];
                var start = wrapped.IndexOf(asset.Source.Replace("\n", "\n    "), StringComparison.Ordinal);
                var prefix = start > 0 ? wrapped.AsSpan(0, start).Count('\n') : 0;
                entries.Add(asset.Id, new(asset.Path ?? $"{asset.Label}.cs", asset.TypeName, asset.MenuPath,
                    analyses.GetValueOrDefault(asset.Id), prefix));
            }
        }
        Artifact = new(new(key, entries, Diagnostics), image.ToArray(), symbols.ToArray());
        if (Success)
        {
            ScriptCache.Store(Artifact);
        }
    }
}
