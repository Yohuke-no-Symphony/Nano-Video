using System.Reflection;
using System.Runtime.Loader;
using VisualMusic.Core.Projects;

namespace VisualMusic.Scripting;

// 仅在工作进程中使用。同一版工程的各个节点共用一次发射和一次程序集加载。
internal sealed class CompiledProject : IDisposable
{
    private readonly AssemblyLoadContext context = new(null, isCollectible: true);
    private readonly Dictionary<Guid, CompiledScript> nodes = [];
    private readonly ProjectScripts project;
    private Assembly? assembly;

    internal CompiledProject(ScriptAsset[] assets)
    {
        project = ProjectScripts.Compile(assets);
    }

    internal ScriptResult Execute(Guid id, ScriptRequest request)
    {
        if (!project.Success)
        {
            return new(null, [], project.Diagnostics);
        }
        if (!nodes.TryGetValue(id, out var node))
        {
            assembly ??= Load();
            node = new CompiledScript(project, id, assembly);
            nodes.Add(id, node);
        }
        return node.Execute(request);
    }

    private Assembly Load()
    {
        using var image = new MemoryStream();
        var emitted = project.Compilation.Emit(image);
        if (!emitted.Success)
        {
            throw new InvalidDataException(string.Join("\n", emitted.Diagnostics));
        }
        image.Position = 0;
        return context.LoadFromStream(image);
    }

    public void Dispose()
    {
        foreach (var node in nodes.Values)
        {
            node.Dispose();
        }
        nodes.Clear();
        assembly = null;
        context.Unload();
    }
}
