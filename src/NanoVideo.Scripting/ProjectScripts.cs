using System.Text;
using Microsoft.CodeAnalysis.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>一个工程的一次静态编译结果。只有工作进程会加载生成的程序集。</summary>
public sealed class ProjectScripts
{
    private readonly Dictionary<Guid, ScriptAnalysis> analyses = [];
    private readonly Dictionary<Guid, ComponentSchema> components = [];
    private readonly Dictionary<Guid, EditorToolSchema> editorTools = [];
    private readonly List<ScriptDiagnostic> diagnostics = [];
    private readonly Dictionary<Guid, SyntaxTree> files = [];
    private readonly CSharpCompilation compilation;

    internal ScriptArtifact Artifact { get; }
    public string CacheKey => Artifact.Build.Key;
    public string? DebugSymbolsPath
    {
        get
        {
            var path = ScriptCache.DirectoryPath is { } root ? Path.Combine(root, CacheKey, "Project.pdb") : null;
            return File.Exists(path) ? path : null;
        }
    }
    public bool FromCache { get; }

    public ScriptAsset[] Scripts { get; }
    public IReadOnlyDictionary<Guid, ComponentSchema> Components => components;
    public IReadOnlyDictionary<Guid, EditorToolSchema> EditorTools => editorTools;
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
                        if (entry.ComponentMenu is { } menu && entry.TypeName is { } typeName)
                        {
                            components.Add(asset.Id, new(asset.Id, typeName, menu, entry.Path, analysis.Ports)
                            {
                                Metadata = analysis.Component
                            });
                        }
                        if (entry.EditorMenu is { } editorMenu && entry.TypeName is { } toolName)
                        {
                            editorTools.Add(asset.Id, new(asset.Id, toolName, editorMenu, entry.Path));
                        }
                    }
                    Scripts[i] = asset with
                    {
                        TypeName = entry.TypeName, MenuPath = entry.MenuPath,
                        Ports = NodePorts(entry.Analysis)
                    };
                }
            }
            return;
        }

        var scriptIds = files.ToDictionary(pair => pair.Value, pair => pair.Key);
        var inspectors = new Dictionary<string, (string Editor, bool Inherit)>(StringComparer.Ordinal);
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
                if (symbol is null)
                {
                    continue;
                }
                var markers = symbol.GetAttributes().Where(ScriptCompilation.IsEntry).ToArray();
                foreach (var editor in symbol.GetAttributes().Where(attribute =>
                    ScriptCompilation.Matches<CustomEditorAttribute>(attribute.AttributeClass)))
                {
                    if (editor.ApplicationSyntaxReference is not { } location ||
                        location.SyntaxTree != tree || !declaration.Span.Contains(location.Span))
                    {
                        continue;
                    }
                    if (symbol.IsGenericType || symbol.IsAbstract || symbol.ContainingType is not null ||
                        symbol.IsFileLocal || editor.ConstructorArguments is not
                            [{ Value: INamedTypeSymbol { TypeKind: TypeKind.Class } target }, { Value: bool inherit }] ||
                        !inspectors.TryAdd(target.ToDisplayString(), (symbol.ToDisplayString(), inherit)))
                    {
                        var position = declaration.Identifier.GetLocation().GetLineSpan().StartLinePosition;
                        diagnostics.Add(ScriptDiagnostic.Localized("VM2016", "ScriptCustomEditor",
                            position.Line + 1, position.Character + 1, true) with
                        {
                            ScriptId = asset.Id, FilePath = tree.FilePath, Length = declaration.Identifier.Span.Length
                        });
                    }
                }
                if (markers.FirstOrDefault() is not { ApplicationSyntaxReference: { } syntax } marker ||
                    syntax.SyntaxTree != tree || !declaration.Span.Contains(syntax.Span))
                {
                    continue;
                }
                var isComponent = markers.Any(ScriptCompilation.IsComponentEntry);
                var isEditorTool = markers.Any(item => ScriptCompilation.Matches<EditorToolAttribute>(item.AttributeClass));
                var path = marker.ConstructorArguments.FirstOrDefault().Value as string;
                if (typeName is not null || markers.Length != 1 || symbol.IsAbstract || symbol.IsGenericType ||
                    symbol.ContainingType is not null || symbol.IsFileLocal ||
                    !symbol.InstanceConstructors.Any(c => c.Parameters.Length == 0 && c.DeclaredAccessibility == Accessibility.Public) ||
                    string.IsNullOrWhiteSpace(path) || path.Split('/').Any(string.IsNullOrWhiteSpace))
                {
                    var point = declaration.Identifier.GetLocation().GetLineSpan().StartLinePosition;
                    var componentError = isComponent || components.ContainsKey(asset.Id);
                    var toolError = isEditorTool || editorTools.ContainsKey(asset.Id);
                    var errorId = toolError ? "VM2020" : componentError ? "VM2010" : "VM2005";
                    var messageId = toolError || markers.Length > 1 || typeName is not null
                        ? "ScriptEditorToolClass" : componentError ? "ScriptComponentClass" : "ScriptMenuClass";
                    diagnostics.Add(ScriptDiagnostic.Localized(errorId, messageId, point.Line + 1, point.Character + 1, true) with
                    {
                        ScriptId = asset.Id, FilePath = tree.FilePath, Length = declaration.Identifier.Span.Length
                    });
                    continue;
                }
                var menuPath = string.Join('/', path.Split('/').Select(value => value.Trim()));
                typeName = symbol.ToDisplayString();
                var node = new ScriptCompilation(compilation, declaration);
                var result = node.Analyze([], token);
                analyses[asset.Id] = result;
                if (isEditorTool)
                {
                    editorTools.Add(asset.Id, new(asset.Id, typeName, menuPath, tree.FilePath));
                }
                else if (isComponent)
                {
                    components.Add(asset.Id, new(asset.Id, typeName, menuPath, tree.FilePath, result.Ports)
                    {
                        Metadata = result.Component
                    });
                }
                else
                {
                    menu = menuPath;
                }
                diagnostics.AddRange(result.Diagnostics.Select(issue => issue with { ScriptId = asset.Id, FilePath = tree.FilePath }));
            }
            var ports = NodePorts(analyses.GetValueOrDefault(asset.Id));
            Scripts[index] = asset with { MenuPath = menu, TypeName = typeName, Ports = ports };
        }
        // 编辑器可以在另一个文件中声明。先收集整个工程，再从具体类型向基类查找。
        foreach (var schema in components.Values.ToArray())
        {
            foreach (var type in schema.BaseTypes.Prepend(schema.TypeName))
            {
                if (!inspectors.TryGetValue(type, out var editor) || type != schema.TypeName && !editor.Inherit)
                {
                    continue;
                }
                var metadata = schema.Metadata! with { CustomEditorType = editor.Editor };
                components[schema.ScriptId] = schema with { Metadata = metadata };
                analyses[schema.ScriptId] = analyses[schema.ScriptId] with { Component = metadata };
                break;
            }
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
                    analyses.GetValueOrDefault(asset.Id), prefix, components.GetValueOrDefault(asset.Id)?.MenuPath,
                    editorTools.GetValueOrDefault(asset.Id)?.MenuPath));
            }
        }
        Artifact = new(new(key, entries, Diagnostics), image.ToArray(), symbols.ToArray());
        if (Success)
        {
            ScriptCache.Store(Artifact);
        }
    }

    private static NodePort[] NodePorts(ScriptAnalysis? analysis) =>
        analysis is { IsComponent: false, IsEditorTool: false } ? analysis.Ports.Select(port => port.ToNodePort()).ToArray() : [];
}
