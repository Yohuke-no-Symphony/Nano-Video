using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using VisualMusic.Core.Projects;

namespace VisualMusic.Scripting;

/// <summary>一个工程的一次静态编译结果。只有工作进程会加载生成的程序集。</summary>
public sealed class ProjectScripts
{
    private readonly Dictionary<Guid, ScriptAnalysis> analyses = [];
    private readonly List<ScriptDiagnostic> diagnostics = [];
    internal CSharpCompilation Compilation { get; }

    public ScriptAsset[] Scripts { get; }
    public ScriptDiagnostic[] Diagnostics => diagnostics.ToArray();
    public bool Success => !diagnostics.Any(item => item.IsError);
    public string Message => string.Join("\n", diagnostics.Where(item => item.IsError)
        .Select(item => $"{item.FilePath} ({item.Line},{item.Column}) {item.Id} {item.Message}"));

    public ScriptAnalysis Analysis(Guid id)
    {
        return analyses.TryGetValue(id, out var value) ? value :
            new([], [new("VM2005", "请为可实例化的节点类声明 NodeMenu。", 1, 1, true)], false);
    }

    public static ProjectScripts Compile(IEnumerable<ScriptAsset> scripts, CancellationToken token = default) =>
        new(scripts.ToArray(), token);

    private ProjectScripts(ScriptAsset[] scripts, CancellationToken token)
    {
        Scripts = scripts;
        var trees = new Dictionary<SyntaxTree, int>();
        for (var i = 0; i < scripts.Length; i++)
        {
            var asset = scripts[i];
            if (asset.Kind == "Shader")
            {
                continue;
            }
            var path = asset.Path ?? $"{asset.Label}-{asset.Id:N}.cs";
            if (asset.Missing)
            {
                diagnostics.Add(new("VM2006", "工程脚本文件缺失。", 1, 1, true) { FilePath = path });
                continue;
            }
            var tree = CSharpSyntaxTree.ParseText(ScriptClassSource.Upgrade(asset), new(LanguageVersion.CSharp14),
                path, cancellationToken: token);
            trees.Add(tree, i);
        }
        Compilation = CSharpCompilation.Create("VisualMusic.Project", trees.Keys, ScriptCompilation.References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release));
        if (trees.Count == 0)
        {
            return;
        }

        foreach (var error in Compilation.GetDiagnostics(token).Where(item =>
                     item.Severity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error))
        {
            var location = error.Location.GetLineSpan();
            diagnostics.Add(new(error.Id, error.GetMessage(), location.StartLinePosition.Line + 1,
                location.StartLinePosition.Character + 1, error.Severity == DiagnosticSeverity.Error)
            {
                FilePath = location.Path, Length = Math.Max(1, error.Location.SourceSpan.Length)
            });
        }
        foreach (var (tree, index) in trees)
        {
            var model = Compilation.GetSemanticModel(tree);
            var asset = scripts[index];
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
                    diagnostics.Add(new("VM2005", "每个文件限一个带 NodeMenu 的非抽象、非泛型顶层节点类，需公开无参构造和有效菜单路径。",
                        point.Line + 1, point.Character + 1, true) { FilePath = tree.FilePath, Length = declaration.Identifier.Span.Length });
                    continue;
                }
                menu = string.Join('/', path.Split('/').Select(value => value.Trim()));
                typeName = symbol.ToDisplayString();
                var node = new ScriptCompilation(Compilation, declaration);
                var result = node.Analyze([], token);
                analyses[asset.Id] = result;
                diagnostics.AddRange(result.Diagnostics.Select(issue => issue with { FilePath = tree.FilePath }));
            }
            var ports = analyses.TryGetValue(asset.Id, out var item) ? item.Ports.Select(p => p.ToNodePort()).ToArray() : [];
            Scripts[index] = asset with { MenuPath = menu, TypeName = typeName, Ports = ports };
        }
    }
}
