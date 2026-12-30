namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    public static string OutputReference(Guid timelineId) => $"timeline-{timelineId:N}-valid";

    /// <summary>Retains the project and dependencies actually used by a successful output job. The original files may be gone.</summary>
    public async Task<ProjectVersion> RetainOutputAsync(VersionSnapshot frozen, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        frozen.Verify();
        if (frozen.Origin.Path != project.Path)
        {
            throw Invalid(frozen.Origin.Path);
        }
        var document = frozen.Origin.Document;
        var reference = OutputReference(document.TimelineId);
        if (frozen.VersionId is { } id)
        {
            using var access = Access(write: true);
            var manifest = ReadManifest(id);
            var references = ReadReferences();
            references[reference] = id;
            JsonFile.Write(IndexPath, references);
            return manifest.Describe(id);
        }
        return await SaveDesignAsync(reference, document, frozen.File.DirectoryPath, token).ConfigureAwait(false);
    }

    /// <summary>Returns only complete versions of the output timeline itself. Nested variant versions cannot replace the entire work.</summary>
    public string? ValidVersion()
    {
        var references = References();
        var id = project.Document.TimelineId;
        if (references.TryGetValue(OutputReference(id), out var version))
        {
            return version;
        }
        return project.Document.Timelines.Any(t => t.Id == id && t.Variant is not null)
            ? references.GetValueOrDefault(CompositionVariants.ValidReference(id)) : null;
    }

    /// <summary>Inspects the current output and nested variants without modifying them. Recapture source versions before applying updates.</summary>
    public async Task<CompositionUpdate[]> ConflictsAsync(CancellationToken token = default)
    {
        var output = await CompositionVariants.RefreshOutputAsync(project, token).ConfigureAwait(false);
        output.ThrowIfFailed();
        return output.Conflicts;
    }
}
