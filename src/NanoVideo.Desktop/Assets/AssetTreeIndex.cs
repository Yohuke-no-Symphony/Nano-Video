using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Assets;

internal sealed record AssetTreeIndex(ProjectDocument Document, AssetInfo[] Items, Dictionary<Guid, Guid[]> References)
{
    // Script and editor view references can require semantic analysis. Keep it off the UI thread on open.
    internal static AssetTreeIndex Create(ProjectDocument document, Action<int, int, string> progress,
        string? directory = null)
    {
        var items = AssetDatabase.DescribeAssets(document);
        var index = directory is null ? null : new AssetImportIndex(directory, document, items);
        var owners = items.Where(item => item.ParentAssetId.HasValue || item.Type is not
            (AssetType.Folder or AssetType.Image or AssetType.Video or AssetType.Audio or AssetType.Midi)).ToArray();
        var references = new Dictionary<Guid, Guid[]>();
        for (var i = 0; i < owners.Length; i++)
        {
            var owner = owners[i];
            progress(i, owners.Length, owner.Path ?? owner.Name);
            references.Add(owner.Id, index?.References(owner) ?? Resolve(document, owner.Id).ToArray());
        }
        return new(document, items, references);
    }

    internal static IEnumerable<Guid> Resolve(ProjectDocument document, Guid id) =>
        AssetDatabase.Usages(document, id).Select(usage => usage.AssetId);
}
