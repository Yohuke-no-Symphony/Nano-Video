using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Creates an independently editable composition variant and calculates updates against the last accepted source version.</summary>
public static partial class CompositionVariants
{
    public static async Task<ProjectDocument> CreateAsync(ProjectFile file, Guid sourceId, string name,
        string folder = "Assets", CancellationToken token = default)
    {
        var document = TimelineFiles.Capture(file.Document);
        var source = Find(document, sourceId);
        var created = TimelineFiles.Create(document, name, folder: folder);
        var target = Find(created, created.TimelineId);
        var ids = VariantProjection.Register(source);
        var projected = VariantProjection.Project(source, target, ids);
        var versions = For(file, document, sourceId);
        var basis = await versions.SaveAsync(BaseReference(target.Id), token: token).ConfigureAwait(false);
        var variant = projected with { Variant = new(sourceId, basis.Id) { ObjectIds = ids } };
        var result = Replace(created, variant);
        CompositionGraph.Validate(result);
        await RememberValidAsync(file with { Document = result }, target.Id, token).ConfigureAwait(false);
        return result;
    }

    public static Task<ProjectVersion> RememberValidAsync(ProjectFile file, Guid variantId, CancellationToken token = default)
    {
        var document = TimelineFiles.Capture(file.Document);
        if (Find(document, variantId).Variant is null)
        {
            throw Missing();
        }
        return For(file, document, variantId).SaveAsync(ValidReference(variantId), token: token);
    }

    public static Guid[] Affected(ProjectDocument document, Guid variantId)
    {
        var parents = TimelineFiles.Capture(document).Timelines.SelectMany(t =>
            t.Sequence.Tracks.SelectMany(track => track.Clips).Select(c => c.CompositionId)
                .Append(t.Variant?.SourceId).OfType<Guid>().Distinct().Select(id => (Child: id, Parent: t.Id)))
            .ToLookup(pair => pair.Child, pair => pair.Parent);
        var visited = new HashSet<Guid> { variantId };
        var pending = new Queue<Guid>();
        pending.Enqueue(variantId);
        while (pending.TryDequeue(out var id))
        {
            foreach (var parent in parents[id])
            {
                if (visited.Add(parent))
                {
                    pending.Enqueue(parent);
                }
            }
        }
        return document.Timelines.Where(t => t.Id != variantId && visited.Contains(t.Id)).Select(t => t.Id).ToArray();
    }

    internal static ProjectDocument Replace(ProjectDocument document, TimelineDocument item)
    {
        var updated = document with { Timelines = document.Timelines.Select(t => t.Id == item.Id ? item : t).ToArray() };
        return item.Id == document.TimelineId ? TimelineFiles.Activate(updated, item.Id) : updated;
    }

    private static ProjectVersions For(ProjectFile file, ProjectDocument document, Guid id) =>
        new(file with { Document = TimelineFiles.Activate(document, id) });

    private static TimelineDocument Find(ProjectDocument document, Guid id) =>
        document.Timelines.FirstOrDefault(t => t.Id == id) ?? throw Missing();

    private static InvalidDataException Missing() => new(LanguageCatalog.Get("VariantMissing"));
    internal static string BaseReference(Guid id) => $"variant-{id:N}-base";
    internal static string ValidReference(Guid id) => $"variant-{id:N}-valid";
}
