using System.Reflection;
using System.Runtime.Loader;

namespace NanoVideo.Scripting;

// Worker only. All nodes in one project revision share a single assembly emission and load.
internal sealed partial class CompiledProject(ScriptArtifact artifact) : IDisposable
{
    private readonly AssemblyLoadContext context = new(null, isCollectible: true);
    private readonly Dictionary<Guid, CompiledScript> nodes = [];
    private Assembly? assembly;

    internal ScriptResult Execute(Guid id, ScriptRequest request)
    {
        if (artifact.Build.Diagnostics.Any(d => d.IsError))
        {
            return new(null, [], artifact.Build.Diagnostics);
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
            assembly ??= Load();
            node = new CompiledScript(artifact.Build, id, assembly);
            nodes.Add(id, node);
        }
        return node.Execute(request);
    }

    private Assembly Load()
    {
        using var image = new MemoryStream(artifact.Image, writable: false);
        using var symbols = new MemoryStream(artifact.Symbols, writable: false);
        return context.LoadFromStream(image, symbols);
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
        window?.Dispose();
        window = null;
        assembly = null;
        context.Unload();
        if (errors is not null)
        {
            throw new AggregateException(errors);
        }
    }
}
