using System.ComponentModel;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Scripting;

public sealed partial class ProjectScripts
{
    public IReadOnlyDictionary<string, string> AssemblyKeys { get; } = new Dictionary<string, string>();
    public IEnumerable<(string Name, ReadOnlyMemory<byte> Image)> AssemblyImages =>
        Artifact.Modules.Select(module => (module.Name, (ReadOnlyMemory<byte>)module.Image));
    private ProjectResource[] assemblyInputs = [];

    public bool MatchesRuntime(ProjectDocument document)
    {
        var ids = ScriptAssemblyPlan.RuntimeScripts(document);
        return assemblyInputs.SequenceEqual(document.Resources.Where(ScriptAssemblyPlan.IsInput)) &&
            Scripts.Where(s => s.Kind != "Shader").Select(Identity).SequenceEqual(
                document.Scripts.Where(s => ids.Contains(s.Id)).Select(Identity));

        static (Guid, string?, string, string, bool) Identity(ScriptAsset s) =>
            (s.Id, s.Path, s.Kind, s.Source, s.Missing);
    }

    public string[] RebuiltAssemblies { get; } = [];

    /// <summary>Reclaims verified local builds containing source IDs removed from a complete project.</summary>
    public static int PruneDeletedScripts(string projectDirectory, IReadOnlySet<Guid> deleted, CancellationToken token = default)
    {
        return deleted.Count == 0 ? 0 : new ScriptCache(projectDirectory).Prune(deleted, token);
    }

    public static ProjectScripts CompileProject(IEnumerable<ScriptAsset> scripts, IEnumerable<ProjectResource> resources,
        Func<ProjectResource, byte[]>? readLibrary, bool runtimeOnly, CancellationToken token = default,
        string? projectDirectory = null, IReadOnlySet<Guid>? force = null, bool overlapEmission = false)
    {
        token.ThrowIfCancellationRequested();
        var sources = scripts.ToArray();
        try
        {
            var inputs = resources.Where(ScriptAssemblyPlan.IsInput).ToArray();
            var plan = ScriptAssemblyPlan.Create(sources, inputs, runtimeOnly).Where(g => !g.EnableAvalonia).ToArray();
            if (runtimeOnly)
            {
                var included = plan.SelectMany(g => g.Scripts).Select(s => s.Id).ToHashSet();
                sources = sources.Where(s => s.Kind == "Shader" || included.Contains(s.Id)).ToArray();
            }
            var libraries = plan.SelectMany(g => g.Libraries).DistinctBy(r => r.Id)
                .ToDictionary(resource => resource.Id, resource => ReadLibrary(resource, readLibrary));
            if (libraries.Values.Select(l => l.Name).Concat(plan.Select(g => g.Name))
                .Distinct(StringComparer.OrdinalIgnoreCase).Count() != libraries.Count + plan.Length)
            {
                throw new InvalidDataException(LanguageCatalog.Format("AssemblyInvalid", ".dll"));
            }
            var cache = new ScriptCache(projectDirectory);
            var builds = BuildAsync(plan, libraries, cache, force, token, overlapEmission).GetAwaiter().GetResult();
            var native = plan.Length == 0 ? [] : ScriptAssemblyPlan.NativeLibraries(inputs, runtimeOnly)
                .Select(resource => ReadNative(resource, readLibrary)).ToArray();
            return new(sources, builds, libraries.Values, null, native) { assemblyInputs = inputs, cache = cache };
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException or
            InvalidDataException or BadImageFormatException or Win32Exception)
        {
            token.ThrowIfCancellationRequested();
            return new(sources, [], [], new("VM2060", error.Message, 1, 1, true));
        }
    }

    private static ScriptModule ReadNative(ProjectResource resource, Func<ProjectResource, byte[]>? read)
    {
        if (read is null || resource.Name != Path.GetFileName(resource.Name))
        {
            throw new InvalidDataException(LanguageCatalog.Format("AssemblyInvalid", resource.Path));
        }
        var data = read(resource);
        return new(resource.Name, Convert.ToHexString(SHA256.HashData(data)), data, []);
    }

    private static ScriptModule ReadLibrary(ProjectResource resource, Func<ProjectResource, byte[]>? read)
    {
        if (read is null)
        {
            throw new InvalidDataException(LanguageCatalog.Format("AssemblyInvalid", resource.Path));
        }
        var data = read(resource);
        using var pe = new PEReader(new MemoryStream(data, writable: false));
        if (!pe.HasMetadata || !pe.GetMetadataReader().IsAssembly)
        {
            throw new InvalidDataException(LanguageCatalog.Format("AssemblyInvalid", resource.Path));
        }
        var metadata = pe.GetMetadataReader();
        var name = metadata.GetString(metadata.GetAssemblyDefinition().Name);
        if (ScriptCompilation.Compiler.ReferenceFiles.Any(path =>
            Path.GetFileNameWithoutExtension(path).Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException(LanguageCatalog.Format("AssemblyInvalid", resource.Path));
        }
        return new(name, Convert.ToHexString(SHA256.HashData(data)), data, []);
    }

    private static async Task<ScriptAssemblyResult[]> BuildAsync(ScriptAssemblyGroup[] groups,
        Dictionary<Guid, ScriptModule> libraries, ScriptCache cache, IReadOnlySet<Guid>? force, CancellationToken token,
        bool overlapEmission)
    {
        using var slots = new SemaphoreSlim(Math.Max(1, Environment.ProcessorCount / 2));
        var tasks = new Dictionary<string, Task<ScriptAssemblyResult>>(StringComparer.OrdinalIgnoreCase);
        var rebuild = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            // The plan orders every dependency before its consumers, including implicit default references.
            var forced = force is { Count: > 0 } && (group.Scripts.Any(s => force.Contains(s.Id)) ||
                force.Overlaps(group.DefinitionIds) || group.Libraries.Any(r => force.Contains(r.Id)) ||
                group.References.Any(rebuild.Contains));
            if (forced)
            {
                rebuild.Add(group.Name);
            }
            tasks.Add(group.Name, CompileAsync(group, group.References.Select(name => tasks[name]).ToArray(), forced));
        }
        return await Task.WhenAll(tasks.Values).ConfigureAwait(false);

        async Task<ScriptAssemblyResult> CompileAsync(ScriptAssemblyGroup group, Task<ScriptAssemblyResult>[] dependencies, bool forced)
        {
            var required = await Task.WhenAll(dependencies).ConfigureAwait(false);
            var references = required.Select(r => new ScriptModule(r.Request.Name, r.Request.Key, r.Artifact.Image, []))
                .Concat(group.Libraries.Select(r => libraries[r.Id])).ToArray();
            var scripts = group.Scripts;
            var key = ScriptCache.Key(scripts, ScriptClassSource.UpgradeForProject(scripts), group.Name, references, group.EditorOnly);
            var request = new ScriptCompileRequest(group.Name, scripts, references, key, LanguageCatalog.Current,
                "", group.EditorOnly, overlapEmission && groups.Length == 1 && Environment.ProcessorCount > 1);
            if (references.Any(r => r.Image.Length == 0))
            {
                // The dependency already reports the actionable error, so skip its consumers.
                return new(request, new(new(key, [], []), [], []), false);
            }
            if (!forced && cache.Read(key) is { } existing)
            {
                return new(request, existing, true);
            }
            await slots.WaitAsync(token).ConfigureAwait(false);
            try
            {
                var artifact = await ScriptCompilerProcess.RunAsync(request, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (artifact.Image.Length != 0 && !artifact.Build.Diagnostics.Any(d => d.IsError))
                {
                    cache.Store(artifact);
                }
                return new(request, artifact, false);
            }
            finally
            {
                slots.Release();
            }
        }
    }

    private static CSharpCompilation CreateCompilation(string name, IEnumerable<SyntaxTree> sources, ScriptModule[] references) =>
        ScriptCompilation.Compiler.Create(name, sources).AddReferences(references.Where(r => r.Image.Length != 0)
            .Select(module => MetadataReference.CreateFromImage(module.Image)));

    private ProjectScripts(ScriptAsset[] scripts, ScriptAssemblyResult[] results, IEnumerable<ScriptModule> libraries,
        ScriptDiagnostic? error, ScriptModule[]? native = null)
    {
        Scripts = scripts;
        if (error is not null)
        {
            diagnostics.Add(error);
        }
        FromCache = results.Length > 0 && results.All(r => r.Cached);
        AssemblyKeys = results.ToDictionary(r => r.Request.Name, r => r.Request.Key);
        RebuiltAssemblies = results.Where(r => !r.Cached && r.Artifact.Image.Length != 0).Select(r => r.Request.Name).ToArray();
        var key = results.Length == 1 ? results[0].Request.Key :
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(AssemblyKeys.Values))));
        if (native is { Length: > 0 })
        {
            var identity = string.Join('\n', native.Select(module => $"{module.Key}:{module.Name}"));
            key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key + identity)));
        }
        var modules = new List<ScriptModule>(libraries);
        Dictionary<Guid, ScriptEntry> entries = [];
        Dictionary<Guid, string> owners = [];
        foreach (var result in results)
        {
            var request = result.Request;
            var artifact = result.Artifact;
            var metadata = artifact.Build;
            modules.Add(new(request.Name, request.Key, artifact.Image, artifact.Symbols));
            diagnostics.AddRange(metadata.Diagnostics);
            RestoreExtensions(metadata);
            foreach (var item in metadata.Inspectors)
            {
                if (registrations.Any(r => r.Target == item.Target && r.Field == item.Field && r.Drawer == item.Drawer))
                {
                    diagnostics.Add(ScriptDiagnostic.Localized("VM2016", "ScriptCustomEditor", 1, 1, true) with { ScriptId = item.SourceId });
                }
                registrations.Add(item);
            }
            foreach (var window in metadata.Windows)
            {
                if (windows.Values.Any(w => w.MenuPath == window.MenuPath) || !windows.TryAdd(window.Id, window))
                {
                    diagnostics.Add(ScriptDiagnostic.Localized("VM2040", "EditorWindowInvalid", 1, 1, true) with { ScriptId = window.ScriptId });
                }
            }
            var model = new Lazy<CSharpCompilation>(() => EditorCompilation(request));
            foreach (var script in request.Scripts)
            {
                if (metadata.Files.TryGetValue(script.Id, out var entry))
                {
                    entries.Add(script.Id, entry);
                }
                owners.Add(script.Id, request.Name);
                editorModels.Add(script.Id, model);
            }
        }
        Inspectors = new(registrations);
        for (var i = 0; i < scripts.Length; i++)
        {
            var script = scripts[i];
            if (!entries.TryGetValue(script.Id, out var entry))
            {
                continue;
            }
            if (entry.Analysis is { } analysis)
            {
                if (entry.ComponentMenu is { } menu && entry.TypeName is { } type)
                {
                    var component = new ComponentSchema(script.Id, type, menu, entry.Path, analysis.Ports) { Metadata = analysis.Component };
                    if (component.Metadata is { } metadata && Inspectors.Editor(type, component.BaseTypes) is { } editor)
                    {
                        component = component with { Metadata = metadata with { CustomEditorType = editor.Editor } };
                        analysis = analysis with { Component = component.Metadata };
                        entries[script.Id] = entry with { Analysis = analysis };
                    }
                    components.Add(script.Id, component);
                }
                if (entry.EditorMenu is { } editorMenu && entry.TypeName is { } toolName)
                {
                    editorTools.Add(script.Id, new(script.Id, toolName, editorMenu, entry.Path));
                }
                analyses.Add(script.Id, analysis);
            }
            scripts[i] = script with { TypeName = entry.TypeName, MenuPath = entry.MenuPath, Ports = NodePorts(entry.Analysis) };
        }
        var build = new ScriptBuild(key, entries, Diagnostics)
        {
            Inspectors = [.. registrations], Windows = [.. windows.Values], Assemblies = owners
        };
        SaveExtensions(ref build);
        Artifact = new(build, [], []) { Modules = modules.ToArray(), NativeLibraries = native ?? [] };
    }

    private CSharpCompilation EditorCompilation(ScriptCompileRequest request)
    {
        var sources = ScriptClassSource.UpgradeForProject(request.Scripts);
        var trees = request.Scripts.Select((script, index) => CSharpSyntaxTree.ParseText(sources[index],
            new(LanguageVersion.CSharp14), script.Path ?? $"{script.Label}.cs", Encoding.UTF8)).ToArray();
        for (var i = 0; i < trees.Length; i++)
        {
            files[request.Scripts[i].Id] = trees[i];
        }
        return CreateCompilation(request.Name, trees, request.References);
    }
}
