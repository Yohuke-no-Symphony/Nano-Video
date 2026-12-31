using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;

namespace NanoVideo.Compiler;

/// <summary>Compiles an explicit set of syntax trees against the host's API surface.</summary>
public sealed class ManagedCompiler
{
    private readonly MetadataReference[] references;

    public IReadOnlyList<string> ReferenceFiles { get; }

    public ManagedCompiler(params string[] libraries)
    {
        var platform = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator);
        ReferenceFiles = platform.Where(path => Path.GetFileName(path) is "mscorlib.dll" or "netstandard.dll" or "Microsoft.CSharp.dll" ||
                Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
            .Concat(libraries).Distinct().ToArray();
        references = ReferenceFiles.Select(path => MetadataReference.CreateFromFile(path)).ToArray();
    }

    public CSharpCompilation Create(string name, IEnumerable<SyntaxTree> sources) =>
        CSharpCompilation.Create(name, sources, references, new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug, deterministic: true));

    public static EmitResult Emit(CSharpCompilation compilation, Stream image, Stream symbols, CancellationToken token) =>
        compilation.Emit(image, symbols, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb),
            cancellationToken: token);
}
