using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed partial record ScriptVersion(ScriptAsset[] Scripts, ScriptDiagnostic[] Errors, ProjectScripts Build)
{
    internal ProjectScripts EditorBuild { get; init; } = Build;
    internal ProjectScripts AvailableEditors { get; init; } = Build;

    internal ProjectScripts BuildForWindow(string id) =>
        AvailableEditors.Windows.ContainsKey(id) ? AvailableEditors : EditorBuild;

    private static ProjectScripts IsolateFailures(ProjectScripts editor, ProjectScripts runtime, CancellationToken token,
        ProjectResource[] inputs, Func<ProjectResource, byte[]> readLibrary, string? projectDirectory)
    {
        // Reporting uses the complete compilation. Retain independent editors when a broken helper and its dependents
        // cannot load. Never discard runtime dependencies to make an editor compile.
        if (editor.Success || !runtime.Success)
        {
            return editor;
        }
        var candidate = editor;
        while (!candidate.Success)
        {
            var invalid = candidate.Diagnostics.Where(item => item.IsError).Select(item => item.ScriptId).ToHashSet();
            var remaining = candidate.Scripts.Where(script => runtime.Scripts.Any(s => s.Id == script.Id) ||
                !invalid.Contains(script.Id)).ToArray();
            if (remaining.Length == candidate.Scripts.Length || remaining.Length == runtime.Scripts.Length)
            {
                return runtime;
            }
            candidate = ProjectScripts.CompileProject(remaining, inputs, readLibrary, false, token, projectDirectory);
        }
        return candidate;
    }

    internal IReadOnlyDictionary<Guid, byte[]> LibraryImages { get; init; } = new Dictionary<Guid, byte[]>();
    internal ProjectResource[] AssemblyInputs { get; init; } = [];
    internal ProjectResource[] Includes { get; init; } = [];
    private ShaderVariant[] Variants { get; init; } = [];
    private Dictionary<ScriptDiagnostic, Guid> Owners { get; init; } = new(ReferenceEqualityComparer.Instance);
    internal bool Success => !Errors.Any(e => e.IsError);

    internal ProjectDocument ApplyDescriptors(ProjectDocument document)
    {
        var definitions = Scripts.ToDictionary(script => script.Id);
        var scripts = document.Scripts.Select(script =>
        {
            var definition = definitions[script.Id];
            return script with
            {
                MenuPath = definition.MenuPath, TypeName = definition.TypeName,
                Ports = script.Ports.SequenceEqual(definition.Ports) ? script.Ports : definition.Ports
            };
        }).ToArray();
        return scripts.SequenceEqual(document.Scripts) ? document : ScriptAssets.Normalize(document with { Scripts = scripts });
    }

    internal bool Blocks(ProjectDocument document)
    {
        if (Success)
        {
            return false;
        }
        if (Errors.Any(error => error.IsError && error.Id != "HLSL"))
        {
            return true;
        }
        HashSet<Guid> used = [];
        void Visit(Guid id)
        {
            if (!used.Add(id))
            {
                return;
            }
            if (document.Resources.FirstOrDefault(r => r.Id == id) is { Extension: ".nvmat" } resource)
            {
                try
                {
                    if (JsonSerializer.Deserialize<MaterialAsset>(resource.Source) is { } material)
                    {
                        foreach (var shader in material.ActiveShaders())
                        {
                            Visit(shader);
                        }
                    }
                }
                catch (JsonException)
                {
                    // The project inspector reports malformed resources separately from shader compilation.
                }
                return;
            }
            if (document.Resources.Any(r => r.Id == id && r.Extension == ".hlsli") ||
                document.Scripts.Any(s => s.Id == id && s.Kind == "Shader"))
            {
                foreach (var dependency in ResourceReferences.Dependencies(document, id))
                {
                    Visit(dependency);
                }
            }
            if (document.Graphs.FirstOrDefault(g => g.Id == id) is { } graph)
            {
                foreach (var child in graph.Definition?.Effects ?? [])
                {
                    if (child.Enabled && !child.MissingDependency)
                    {
                        VisitEffect(child);
                    }
                }
                foreach (var node in graph.Graph.Nodes)
                {
                    if ((node.MaterialId ?? node.ScriptId) is { } script)
                    {
                        Visit(script);
                    }
                    if (node.GraphId is { } child)
                    {
                        Visit(child);
                    }
                }
            }
            var sequence = id == document.TimelineId ? document.Sequence :
                document.Timelines.FirstOrDefault(t => t.Id == id)?.Sequence;
            if (sequence is not null)
            {
                foreach (var effect in ProjectReferences.Effects(sequence).Where(e => e.Enabled && !e.MissingDependency))
                {
                    VisitEffect(effect);
                }
                foreach (var nested in sequence.Tracks.SelectMany(t => t.Clips).Select(c => c.CompositionId).OfType<Guid>())
                {
                    Visit(nested);
                }
            }
        }
        void VisitEffect(EffectInstance effect)
        {
            if (effect.Material is { } instance)
            {
                Visit(instance.MaterialId);
            }
            if (effect.UsesGraph)
            {
                Visit(effect.GraphId);
            }
        }
        Visit(document.TimelineId);
        return Errors.Any(e => e.IsError && (Owners.TryGetValue(e, out var owner)
            ? used.Contains(owner) : e.ScriptId is { } id && used.Contains(id)));
    }

    private HashSet<Guid> FunctionSources { get; init; } = [];

    private static HashSet<Guid> Functions(IEnumerable<GraphAsset> graphs)
    {
        var nodes = graphs.SelectMany(g => g.Graph.Nodes).Where(node => node.ScriptId.HasValue).ToArray();
        var functions = nodes.Where(node => node.Kind == "ShaderFunction").Select(node => node.ScriptId!.Value).ToHashSet();
        functions.ExceptWith(nodes.Where(node => node.Kind == "Shader").Select(node => node.ScriptId!.Value));
        return functions;
    }

    internal static ScriptVersion Compile(ScriptAsset[] scripts, CancellationToken token = default, ProjectResource[]? resources = null,
        IReadOnlyList<GraphAsset>? graphs = null, string? projectDirectory = null, Func<ProjectResource, byte[]>? libraryReader = null,
        IReadOnlySet<Guid>? force = null)
    {
        var inputs = resources?.Where(ScriptAssemblyPlan.IsInput).ToArray() ?? [];
        // Resolve a managed input once. An external write between the two passes must not split editor and runtime builds.
        var images = new Dictionary<Guid, byte[]>();
        byte[] ReadLibrary(ProjectResource resource)
        {
            if (!images.TryGetValue(resource.Id, out var image))
            {
                image = libraryReader?.Invoke(resource) ?? File.ReadAllBytes(resource.FrozenPath ??
                    AssetDisk.Resolve(projectDirectory ?? throw new InvalidDataException(resource.Path), resource.Path));
                images.Add(resource.Id, image);
            }
            return image;
        }
        var editor = ProjectScripts.CompileProject(scripts, inputs, ReadLibrary, false, token, projectDirectory, force);
        var hasEditorScripts = scripts.Any(script => script.IsEditorOnly);
        // Assembly definitions separate editor groups. Without them the default group can contain
        // editor scripts, so its runtime-only counterpart has a distinct set of sources to rebuild.
        var runtimeForce = !editor.Success || hasEditorScripts && !inputs.Any(r => r.Extension == ".asmdef") ? force : null;
        var build = hasEditorScripts || inputs.Length != 0
            ? ProjectScripts.CompileProject(scripts, inputs, ReadLibrary, true, token, projectDirectory, runtimeForce) : editor;
        var errors = build.Diagnostics.ToList();
        var runtime = build.Scripts.ToDictionary(script => script.Id);
        var result = editor.Scripts.Select(script => runtime.GetValueOrDefault(script.Id, script)).ToArray();
        var variants = ShaderVariant.Collect(resources ?? []);
        var functions = Functions(graphs ?? []);
        Dictionary<ScriptDiagnostic, Guid> owners = new(ReferenceEqualityComparer.Instance);
        for (var index = 0; index < result.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var item = result[index];
            // The referencing graph generates the library entry point. Check PS, VS and CS for standalone shaders.
            if (item.Kind != "Shader" || functions.Contains(item.Id) && variants.All(v => v.ShaderId != item.Id))
            {
                continue;
            }
            var entries = variants.Where(v => v.ShaderId == item.Id).DefaultIfEmpty(
                new(Guid.Empty, item.Id, "PSMain", null, null, "[]")).GroupBy(v => (v.Pixel, v.Vertex, v.Compute, v.Keywords));
            var resolved = false;
            foreach (var group in entries)
            {
                token.ThrowIfCancellationRequested();
                var entry = group.Key;
                try
                {
                    if (item.Missing)
                    {
                        throw new ArgumentException(UiLanguage.Get("MissingSource"));
                    }
                    var source = MaterialProgram.DefineKeywords(JsonSerializer.Deserialize<string[]>(entry.Keywords)!) +
                        ShaderIncludes.Expand(resources ?? [], item.Path ?? "", item.Source);
                    using var pass = new RuntimeEffectPass(source, entry.Pixel, entry.Vertex, entry.Compute);
                    if (!resolved)
                    {
                        result[index] = item with { Ports = ShaderPorts.Resolve(pass, item.Ports, source) };
                        resolved = true;
                    }
                }
                catch (Exception error) when (error is ArgumentException or InvalidDataException or InvalidOperationException)
                {
                    foreach (var variant in group)
                    {
                        var diagnostic = ShaderDiagnostic.Parse(error.Message, item, resources);
                        errors.Add(diagnostic);
                        if (variant.MaterialId != Guid.Empty)
                        {
                            owners.Add(diagnostic, variant.MaterialId);
                        }
                    }
                }
            }
        }
        var shaderGraphs = FunctionGraphs(graphs ?? []);
        CheckFunctions(shaderGraphs, result, resources ?? [], variants, errors, owners, token);
        return new(result, errors.ToArray(), build)
        {
            EditorBuild = editor, AvailableEditors = IsolateFailures(editor, build, token, inputs, ReadLibrary, projectDirectory),
            AssemblyInputs = inputs, LibraryImages = images,
            Includes = resources?.Where(r => r.Extension == ".hlsli").ToArray() ?? [],
            Variants = variants, FunctionSources = functions, ShaderDefinitions = shaderGraphs,
            Owners = owners
        };
    }

    internal ScriptAnalysis ForEditor(Guid id)
    {
        if (Scripts.FirstOrDefault(s => s.Id == id) is not { } asset)
        {
            return new([], Errors, false);
        }
        var ports = asset.Kind == "Shader"
            ? asset.Ports.Where(port => !port.IsOutput && port.Id is not ("input" or "inputB" or "energy" or "motion" or "progress" or "series"))
                .Select(port => new ScriptPort(port.Id, port.Name, port.Type, false, port.Id,
                    port.DefaultValue ?? 0, port.Minimum, port.Maximum)
                {
                    VectorDefaultValue = port.VectorDefaultValue, ExtendedDefaultValue = port.ExtendedDefaultValue,
                    Widget = port.Widget
                }).ToArray()
            : asset.MenuPath is null ? [] : Build.Analysis(id).Ports;
        var diagnostics = asset.IsEditorOnly || Build.Scripts.All(s => s.Id != id) ? EditorBuild.Diagnostics : Errors;
        return new(ports, diagnostics.OrderByDescending(d => d.ScriptId == id).ToArray(), false);
    }

    internal bool Matches(ScriptAsset[] scripts, ProjectResource[]? resources = null,
        IReadOnlyList<GraphAsset>? graphs = null) => scripts.Length == Scripts.Length &&
        (graphs is null || FunctionSources.SetEquals(Functions(graphs)) && ShaderDefinitions.SequenceEqual(FunctionGraphs(graphs))) &&
        (resources is null || AssemblyInputs.SequenceEqual(resources.Where(ScriptAssemblyPlan.IsInput)) &&
            Includes.SequenceEqual(resources.Where(r => r.Extension == ".hlsli")) &&
            Variants.SequenceEqual(ShaderVariant.Collect(resources))) &&
        Scripts.Zip(scripts).All(pair => pair.First.Id == pair.Second.Id && pair.First.Source == pair.Second.Source &&
            pair.First.Path == pair.Second.Path && pair.First.Missing == pair.Second.Missing);
}
