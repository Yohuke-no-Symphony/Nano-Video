using System.Runtime.CompilerServices;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

// 时间轴和素材列表重建时通常共享同一张脚本表，编辑源文件或变更脚本集合才会替换它。
// 弱键只保留每个脚本的引用 ID，释放解析树和语义模型，避免把工程留在全局缓存中。
internal static class DrawResourceReferences
{
    private static readonly ConditionalWeakTable<ScriptAsset[], Lazy<Dictionary<Guid, ScriptAssetUsage>>> index = new();

    internal static IReadOnlyCollection<Guid> Dependencies(ProjectDocument document, Guid id) =>
        Lookup(document.Scripts).GetValueOrDefault(id)?.Resolve(document, false) ?? [];

    internal static bool Uses(ProjectDocument document, Guid id) =>
        Lookup(document.Scripts).Any(pair => pair.Key != id && pair.Value.Resolve(document, false).Contains(id));

    private static Dictionary<Guid, ScriptAssetUsage> Lookup(ScriptAsset[] scripts) =>
        index.GetValue(scripts, static key => new(() => Build(key))).Value;

    private static Dictionary<Guid, ScriptAssetUsage> Build(ScriptAsset[] scripts)
    {
        // Finder 放入的 .cs 在安全模式下还没有节点和端口。只用标记筛选候选，独占行由语法树确认。
        var candidates = scripts.Where(s => !s.Missing && (s.Kind == "Draw" || s.Source.Contains("AssetDatabase", StringComparison.Ordinal) ||
            s.Kind == "Code" && (s.Ports.Any(p => p.IsOutput && p.Type == "Layer") ||
                s.Source.Contains("@resource", StringComparison.Ordinal)))).ToArray();
        if (candidates.Length == 0)
        {
            return [];
        }
        var owners = candidates.Select(s => s.Id).ToHashSet();
        var visible = ScriptBindings.Inputs(scripts, candidates);
        return VersionDrawResources.Inspect(visible, owners);
    }
}
