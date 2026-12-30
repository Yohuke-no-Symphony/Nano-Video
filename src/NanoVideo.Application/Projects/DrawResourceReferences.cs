using System.Runtime.CompilerServices;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

// Rebuilding the timeline or asset list usually reuses the script table. Editing source or changing the script set replaces it.
// Cache only reference IDs per script under weak keys. Release syntax trees and semantic models so the global cache can release the project.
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
        // In safe mode, .cs files added via Finder lack node and port metadata. Filter candidates by marker and verify standalone lines in the syntax tree.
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
