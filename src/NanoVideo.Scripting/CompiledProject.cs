using NanoVideo.Core.Projects;
using System.Reflection;
using System.Runtime.Loader;

namespace NanoVideo.Scripting;

// One collectible context per project revision. Resolve only the supplied assembly images.
internal sealed partial class CompiledProject(ScriptArtifact artifact) : IDisposable
{
    private readonly AssemblyLoadContext context = new(null, isCollectible: true);
    private readonly Dictionary<Guid, CompiledScript> nodes = [];
    private readonly Dictionary<string, Assembly> assemblies = new(StringComparer.OrdinalIgnoreCase);

    internal ScriptResult Execute(Guid id, ScriptRequest request)
    {
        if (artifact.Build.Diagnostics.Any(d => d.IsError))
        {
            return new(null, [], artifact.Build.Diagnostics);
        }
        if (request.Preview is { } preview)
        {
            return DrawPreview(id, preview, request.Frame.AssetDatabase);
        }
        if (TryExecuteExtension(request, out var extensionResult))
        {
            return extensionResult;
        }
        if (request.Window is { } input && request.Editor is { } snapshot && request.Selection is { } selected)
        {
            return DrawWindow(id, input, snapshot, selected);
        }
        if (request.Inspector is { } inspector && artifact.Build.Files.ContainsKey(id))
        {
            return Inspect(id, inspector, request.Frame.AssetDatabase);
        }
        if (!artifact.Build.Files.TryGetValue(id, out var entry) ||
            (entry.ComponentMenu is not null) != (request.Component is not null))
        {
            return new(null, [], [ScriptDiagnostic.Localized("VM2011", "ScriptComponentMissing", 1, 1, true)]);
        }
        if ((entry.EditorMenu is not null) != (request.Editor is not null) ||
            (request.Editor is not null) != (request.Selection is not null))
        {
            return new(null, [], [ScriptDiagnostic.Localized("VM2022", "ScriptEditorToolMissing", 1, 1, true)]);
        }
        if (!nodes.TryGetValue(id, out var node))
        {
            node = new CompiledScript(artifact.Build, id, AssemblyFor(id));
            nodes.Add(id, node);
        }
        return node.Execute(request);
    }

    private Assembly AssemblyFor(Guid id)
    {
        if (assemblies.Count == 0)
        {
            // Dependencies precede their consumers, including managed plug-ins.
            foreach (var module in artifact.Modules)
            {
                assemblies.Add(module.Name, Load(module.Image, module.Symbols));
            }
            if (artifact.Image.Length != 0)
            {
                assemblies.Add(ScriptAssemblyPlan.DEFAULT_NAME, Load(artifact.Image, artifact.Symbols));
            }
        }
        return assemblies[Build.Assemblies.GetValueOrDefault(id, ScriptAssemblyPlan.DEFAULT_NAME)];
    }

    private Assembly Load(byte[] bytes, byte[] pdb)
    {
        using var image = new MemoryStream(bytes, writable: false);
        using var symbols = new MemoryStream(pdb, writable: false);
        return pdb.Length == 0 ? context.LoadFromStream(image) : context.LoadFromStream(image, symbols);
    }

    internal ScriptBuild Build => artifact.Build;

    public void Dispose()
    {
        List<Exception>? errors = null;
        foreach (var node in nodes.Values)
        {
            try
            {
                node.Dispose();
            }
            catch (Exception error)
            {
                (errors ??= []).Add(error);
            }
        }
        nodes.Clear();
        if (previewEditor is IDisposable disposable)
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception error)
            {
                (errors ??= []).Add(error);
            }
        }
        previewEditor = null;
        window?.Dispose();
        window = null;
        assemblies.Clear();
        context.Unload();
        if (errors is not null)
        {
            throw new AggregateException(errors);
        }
    }
}
