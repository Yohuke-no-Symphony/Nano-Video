using System.Text.Json;
using System.Text.Json.Nodes;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public static partial class CompositionVariants
{
    public static Task<CompositionUpdate> CheckAsync(ProjectFile file, Guid variantId, CancellationToken token = default) =>
        CheckCoreAsync(file, variantId, true, token);

    internal static Task<CompositionUpdate> CheckForExportAsync(ProjectFile file, Guid variantId, ProjectDocument basis,
        CancellationToken token = default) => CheckCoreAsync(file, variantId, false, token, basis);

    private static async Task<CompositionUpdate> CheckCoreAsync(ProjectFile file, Guid variantId, bool capture,
        CancellationToken token, ProjectDocument? basis = null)
    {
        var document = TimelineFiles.Capture(file.Document);
        var current = Find(document, variantId);
        var lineage = current.Variant ?? throw Missing();
        var versions = new ProjectVersions(file);
        var previous = basis ?? await versions.ReadAsync(lineage.BaseVersion, token).ConfigureAwait(false);
        var baseline = Find(previous, lineage.SourceId);
        var source = document.Timelines.FirstOrDefault(t => t.Id == lineage.SourceId);
        var valid = versions.References().GetValueOrDefault(ValidReference(variantId));
        var ids = VariantProjection.Register(baseline, lineage.ObjectIds);
        var version = lineage.BaseVersion;
        if (source is not null)
        {
            if (capture)
            {
                var captured = await For(file, document, source.Id)
                    .SaveAsync(PendingReference(variantId), token: token).ConfigureAwait(false);
                version = captured.Id;
            }
            ids = VariantProjection.Register(source, ids);
        }
        token.ThrowIfCancellationRequested();
        var input = new VariantInput(document, current, baseline, source, version, valid, ids, capture);
        return new VariantMerge(input, new Dictionary<string, VariantResolution>()).Build();
    }

    public static CompositionUpdate Resolve(CompositionUpdate update, IReadOnlyDictionary<string, VariantResolution> decisions)
    {
        var next = new Dictionary<string, VariantResolution>(update.Decisions);
        foreach (var (id, resolution) in decisions)
        {
            var conflict = update.Conflicts.FirstOrDefault(c => c.Id == id);
            if (conflict is null || conflict.Kind == VariantConflictKind.MissingSource || !Enum.IsDefined(resolution.Choice))
            {
                throw Stale();
            }
            if (resolution.Choice is VariantChoice.Rebind or VariantChoice.PlaceAfter or VariantChoice.PlaceBefore)
            {
                var supported = resolution.Choice == VariantChoice.Rebind
                    ? conflict.Kind == VariantConflictKind.Removed
                    : conflict.Kind is VariantConflictKind.Anchor or VariantConflictKind.RenderScope;
                if (!supported || resolution.TargetId is not { } target || !conflict.Targets.Contains(target))
                {
                    throw Stale();
                }
            }
            next[id] = resolution;
        }
        return new VariantMerge(update.Input, next).Build();
    }

    public static async Task<ProjectDocument> ApplyAsync(ProjectFile file, CompositionUpdate update,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!update.Input.Captured || update.Conflicts.Length > 0)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("VariantUnresolved"));
        }
        var document = TimelineFiles.Capture(file.Document);
        var current = Find(document, update.VariantId);
        if (!JsonNode.DeepEquals(JsonSerializer.SerializeToNode(current), JsonSerializer.SerializeToNode(update.Current)))
        {
            throw Stale();
        }
        var versions = For(file, document, update.SourceId);
        var latest = await versions.SaveAsync(PendingReference(update.VariantId), token: token).ConfigureAwait(false);
        if (latest.Id != update.SourceVersion)
        {
            throw Stale();
        }
        if (!update.HasChanges)
        {
            return file.Document;
        }
        if (!VariantIntegrity.Valid(update.Candidate, document))
        {
            throw new InvalidDataException(LanguageCatalog.Get("VariantUnresolved"));
        }
        var result = Replace(document, update.Candidate);
        token.ThrowIfCancellationRequested();
        // Retain an accepted basis independently while an unmatched edit still points at it.
        foreach (var version in update.Candidate.Variant!.Unmatched.Select(edit => edit.BaseVersion).Distinct())
        {
            versions.Retain(UnmatchedReference(update.VariantId, version), version);
        }
        versions.Retain(BaseReference(update.VariantId), latest.Id);
        versions.Release(PendingReference(update.VariantId));
        return result;
    }

    private static InvalidOperationException Stale() => new(LanguageCatalog.Get("VariantStale"));
    internal static string PendingReference(Guid id) => $"variant-{id:N}-pending";
    internal static string UnmatchedReference(Guid id, string version) => $"variant-{id:N}-unmatched-{version}";
}
