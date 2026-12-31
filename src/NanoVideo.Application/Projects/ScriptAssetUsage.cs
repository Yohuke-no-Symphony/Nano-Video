using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

// The syntax cache is shared across edits. Resolve paths and searches against the current document, never the cached one.
internal sealed class ScriptAssetUsage
{
    internal HashSet<Guid> Ids { get; } = [];
    internal HashSet<string> Paths { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<string> OptionalPaths { get; } = new(StringComparer.OrdinalIgnoreCase);
    internal HashSet<Guid> OptionalIds { get; } = [];
    internal List<(string Filter, string[] Folders, bool Explicit, Type? Target)> Searches { get; } = [];
    internal bool UsesDirectory { get; set; }

    internal IReadOnlyCollection<Guid> Resolve(ProjectDocument document, bool strict)
    {
        if (Paths.Count == 0 && Searches.Count == 0 && OptionalPaths.Count == 0 && OptionalIds.Count == 0)
        {
            return Ids;
        }
        var result = new HashSet<Guid>(Ids);
        var catalog = new AssetReader(new(AssetDatabase.DescribeAssets(document), []));
        foreach (var id in OptionalIds)
        {
            if (catalog.GetAssetInfo(id) is { Missing: false, Type: not AssetType.Folder })
            {
                result.Add(id);
            }
        }
        foreach (var path in Paths.Concat(OptionalPaths))
        {
            if (catalog.GetAssetInfo(path) is { Type: not AssetType.Folder } item && (!item.Missing || Paths.Contains(path)))
            {
                result.Add(item.Id);
                result.UnionWith(catalog.GetSubAssets(item.Id).Select(child => child.Id));
            }
            else if (strict && Paths.Contains(path))
            {
                throw VersionScope.Missing(path);
            }
        }
        foreach (var (filter, folders, declared, target) in Searches)
        {
            if (declared && strict && folders.FirstOrDefault(folder => !catalog.IsValidFolder(folder)) is { } missing)
            {
                throw VersionScope.Missing(missing);
            }
            foreach (var id in catalog.FindAssets(filter, folders.Length == 0 ? null : folders))
            {
                if (catalog.GetAssetInfo(id) is { Type: not AssetType.Folder } item &&
                    (target is null || AssetReader.Supports(item, target)))
                {
                    result.Add(id);
                }
            }
        }
        return result;
    }
}
