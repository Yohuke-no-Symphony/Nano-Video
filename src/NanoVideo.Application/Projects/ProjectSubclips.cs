using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public static class ProjectSubclips
{
    public static ProjectDocument Add(ProjectDocument document, NamedSubclip item)
    {
        var next = document with { Subclips = [.. document.Subclips, item with { Name = Name(item.Name) }] };
        Validate(next);
        return next;
    }

    public static ProjectDocument Rename(ProjectDocument document, Guid id, string name)
    {
        var item = Find(document, id);
        name = Name(name);
        return item.Name == name ? document : document with
        {
            Subclips = document.Subclips.Select(s => s.Id == id ? s with { Name = name } : s).ToArray()
        };
    }

    public static ProjectDocument Duplicate(ProjectDocument document, Guid id, Guid newId, string name) =>
        Add(document, Find(document, id) with { Id = newId, Name = name });

    public static ProjectDocument Remove(ProjectDocument document, Guid id)
    {
        _ = Find(document, id);
        return document with { Subclips = document.Subclips.Where(s => s.Id != id).ToArray() };
    }

    /// <summary>只复制本次生成了新媒体标识的选段，沿用同一份媒体的合成副本共享原选段。</summary>
    public static ProjectDocument CopyForAssets(ProjectDocument target, ProjectDocument source,
        IReadOnlyDictionary<Guid, Guid> assetIds)
    {
        List<NamedSubclip> copies = [];
        foreach (var item in source.Subclips)
        {
            var selection = item.Selection;
            if (assetIds.TryGetValue(selection.AssetId, out var id) && id != selection.AssetId)
            {
                copies.Add(item with { Id = Guid.NewGuid(), Selection = selection with { AssetId = id } });
            }
        }
        return copies.Count == 0 ? target : target with { Subclips = [.. target.Subclips, .. copies] };
    }

    internal static void Validate(ProjectDocument document)
    {
        if (document.Subclips is null)
        {
            throw Invalid();
        }
        if (document.Subclips.Length == 0)
        {
            return;
        }
        var assets = document.Assets.ToDictionary(a => a.Id);
        var ids = new HashSet<Guid>(assets.Keys) { Guid.Empty, AssetFolders.Root };
        ids.UnionWith(document.Folders.Select(f => f.Id));
        ids.UnionWith(document.Timelines.Select(t => t.Id));
        ids.UnionWith(document.Graphs.Select(g => g.Id));
        ids.UnionWith(document.Resources.Select(r => r.Id));
        ids.UnionWith(document.Scripts.Select(s => s.Id));
        foreach (var item in document.Subclips)
        {
            if (item is null || !ids.Add(item.Id) || string.IsNullOrWhiteSpace(item.Name) ||
                item.Selection is not { } selection || !assets.TryGetValue(selection.AssetId, out var asset) ||
                !selection.Accepts(asset))
            {
                throw Invalid();
            }
        }
    }

    private static NamedSubclip Find(ProjectDocument document, Guid id) =>
        document.Subclips.FirstOrDefault(s => s.Id == id) ?? throw Invalid();

    private static string Name(string name) => string.IsNullOrWhiteSpace(name) ? throw Invalid() : name.Trim();
    private static InvalidDataException Invalid() => new(LanguageCatalog.Get("ProjectInvalidSubclip"));
}
