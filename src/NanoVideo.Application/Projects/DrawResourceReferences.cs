using System.Runtime.CompilerServices;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

// 时间轴和素材列表重建时通常共享同一张脚本表，编辑源文件或变更脚本集合才会替换它。
// 弱键只保留每个脚本的引用 ID，释放解析树和语义模型，避免把工程留在全局缓存中。
internal static class DrawResourceReferences
{
    private static readonly ConditionalWeakTable<ScriptAsset[], Lazy<Dictionary<Guid, IReadOnlyCollection<Guid>>>> index = new();

    internal static IReadOnlyCollection<Guid> Dependencies(ScriptAsset[] scripts, Guid id) =>
        scripts.Length == 0 ? [] : Lookup(scripts).GetValueOrDefault(id, []);

    internal static bool Uses(ScriptAsset[] scripts, Guid id) =>
        scripts.Length > 0 && Lookup(scripts).Any(pair => pair.Key != id && pair.Value.Contains(id));

    private static Dictionary<Guid, IReadOnlyCollection<Guid>> Lookup(ScriptAsset[] scripts) =>
        index.GetValue(scripts, static key => new(() => Build(key))).Value;

    private static Dictionary<Guid, IReadOnlyCollection<Guid>> Build(ScriptAsset[] scripts)
    {
        // Finder 放入的 .cs 在安全模式下还没有节点和端口。只用标记筛选候选，独占行由语法树确认。
        var candidates = scripts.Where(s => !s.Missing && (s.Kind == "Draw" ||
            s.Kind == "Code" && (s.Ports.Any(p => p.IsOutput && p.Type == "Layer") ||
                s.Source.Contains("@resource", StringComparison.Ordinal)))).ToArray();
        if (candidates.Length == 0)
        {
            return [];
        }
        var owners = candidates.Select(s => s.Id).ToHashSet();
        var scopes = candidates.Select(ScriptCopy.Scope).ToHashSet();
        var visible = scripts.Where(s => !s.Missing && s.Kind != "Shader" && (owners.Contains(s.Id) ||
            !s.IsNode && !ScriptClassSource.IsGenerated(s.Source) && scopes.Contains(ScriptCopy.Scope(s)))).ToArray();
        return VersionDrawResources.Inspect(visible, owners);
    }
}
