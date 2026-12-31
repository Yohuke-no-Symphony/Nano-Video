using System.Collections.Frozen;
using NanoVideo.Application.Projects;

namespace NanoVideo.Application.Library;

public sealed class AssetImportReview
{
    private readonly HashSet<Guid> available;

    internal AssetImportReview(AssetPackage package, ProjectFile target, AssetImportItem[] items,
        HashSet<Guid> available, Dictionary<string, string?> revisions, IReadOnlyDictionary<Guid, Guid> replacements)
    {
        Package = package;
        Target = target;
        Items = items;
        this.available = available;
        Revisions = revisions;
        Replacements = replacements.ToFrozenDictionary();
    }

    public IReadOnlyDictionary<Guid, Guid> Replacements { get; }

    public AssetImportReview WithReplacements(IReadOnlyDictionary<Guid, Guid> replacements,
        CancellationToken token = default)
    {
        var updated = Package.Review(Target, replacements, token);
        foreach (var (path, digest) in Revisions)
        {
            if (updated.Revisions.TryGetValue(path, out var current) && current != digest)
            {
                throw new IOException(NanoVideo.Localization.LanguageCatalog.Get("ExternalChangesPending"));
            }
        }
        return updated;
    }

    public ProjectFile Target { get; }
    public AssetPackage Package { get; }
    public AssetImportItem[] Items { get; }
    internal IReadOnlyDictionary<string, string?> Revisions { get; }

    public Guid[] MissingDependencies(IReadOnlyDictionary<Guid, AssetImportAction> choices)
    {
        var selected = Items.Where(item => choices.GetValueOrDefault(item.Id, AssetImportAction.Skip)
            is AssetImportAction.Copy or AssetImportAction.Import or AssetImportAction.Update).ToArray();
        var included = selected.Select(item => item.Id).ToHashSet();
        return selected.SelectMany(item => item.Dependencies)
            .Where(id => !available.Contains(id) && !included.Contains(id)).Distinct().Order().ToArray();
    }

    public IReadOnlyDictionary<Guid, string> TargetPaths(IReadOnlyDictionary<Guid, AssetImportAction> choices) =>
        Package.Destinations(Target, Items, choices, Replacements);

    public ProjectWritePlan Prepare(IReadOnlyDictionary<Guid, AssetImportAction> choices, CancellationToken token = default) =>
        Package.Prepare(this, choices, token);
}
