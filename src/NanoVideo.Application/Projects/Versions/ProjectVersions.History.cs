using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    /// <summary>Collects all direct versions needed by the current design, undo and redo before replacing active references.</summary>
    public string[] ProtectedVersions(IEnumerable<ProjectDocument>? history = null) =>
        [.. ProtectedVersions((history ?? []).Prepend(project.Document), References())];

    /// <summary>Removes only automatic references unused by the current project and its history. Named versions require explicit release.</summary>
    public VersionCleanup CollectHistory(IEnumerable<ProjectDocument> history, IEnumerable<string>? retainedVersions = null)
    {
        ArgumentNullException.ThrowIfNull(history);
        var documents = history.Prepend(project.Document).ToArray();
        var managed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var timeline in documents.SelectMany(doc => doc.Timelines))
        {
            managed.Add(OutputReference(timeline.Id));
            if (timeline.Variant is { } lineage)
            {
                managed.Add(CompositionVariants.BaseReference(timeline.Id));
                managed.Add(CompositionVariants.ValidReference(timeline.Id));
                foreach (var edit in lineage.Unmatched)
                {
                    managed.Add(CompositionVariants.UnmatchedReference(timeline.Id, edit.BaseVersion));
                }
            }
        }
        using var access = Access(write: true);
        var references = ReadReferences();
        var protectedIds = ProtectedVersions(documents, references);
        protectedIds.UnionWith(retainedVersions ?? []);
        var expired = references.Keys.Where(key => IsManaged(key) && !managed.Contains(key)).ToArray();
        foreach (var name in expired)
        {
            references.Remove(name);
        }
        return CollectCore(references, protectedIds, expired.Length > 0);
    }

    internal void FinishRefresh(Dictionary<string, string> pending, Dictionary<Guid, (string? Expected, string Updated)> accepted)
    {
        using var access = Access(write: true);
        var references = ReadReferences();
        foreach (var (key, version) in pending)
        {
            if (references.GetValueOrDefault(key) == version)
            {
                references.Remove(key);
            }
        }
        // Manual reviews and other windows may advance the baseline during refresh. Switch references only after validating the whole group.
        if (accepted.Any(pair => references.GetValueOrDefault(CompositionVariants.BaseReference(pair.Key)) != pair.Value.Expected))
        {
            JsonFile.Write(IndexPath, references);
            throw new VariantStaleException();
        }
        foreach (var (variant, version) in accepted)
        {
            references[CompositionVariants.BaseReference(variant)] = version.Updated;
        }
        JsonFile.Write(IndexPath, references);
    }

    private static bool IsManaged(string name) => name.Split('-') switch
    {
        ["timeline", var id, "valid"] => Guid.TryParseExact(id, "N", out _),
        ["variant", var id, "base" or "valid" or "pending"] => Guid.TryParseExact(id, "N", out _),
        ["variant", var id, "unmatched", var hash] => Guid.TryParseExact(id, "N", out _) && IsDigest(hash),
        _ => false
    };

    private static HashSet<string> ProtectedVersions(IEnumerable<ProjectDocument> documents,
        IReadOnlyDictionary<string, string> references)
    {
        var retained = new HashSet<string>(StringComparer.Ordinal);
        foreach (var document in documents)
        {
            retained.UnionWith(Bases(document));
            foreach (var timeline in document.Timelines)
            {
                if (references.TryGetValue(OutputReference(timeline.Id), out var output))
                {
                    retained.Add(output);
                }
                if (timeline.Variant is not null &&
                    references.TryGetValue(CompositionVariants.ValidReference(timeline.Id), out var valid))
                {
                    retained.Add(valid);
                }
            }
        }
        return retained;
    }

    private static IEnumerable<string> Bases(ProjectDocument document) =>
        document.Timelines.Select(t => t.Variant).OfType<CompositionVariant>()
            .SelectMany(variant => variant.Unmatched.Select(edit => edit.BaseVersion).Prepend(variant.BaseVersion));
}
