namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    public static string OutputReference(Guid timelineId) => $"timeline-{timelineId:N}-valid";

    /// <summary>输出成功后保留任务实际使用的工程和依赖。原文件无需再存在。</summary>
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
        return await SaveDesignAsync(reference, document, false, frozen.File.DirectoryPath, token).ConfigureAwait(false);
    }

    /// <summary>只返回当前输出时间线自身的完整版本。嵌套变体的有效版本不能替代整个作品。</summary>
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

    /// <summary>只读检查当前输出及其嵌套变体。返回值仅用于诊断，应用更新前须重新捕获源版本。</summary>
    public async Task<CompositionUpdate[]> ConflictsAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var file = TimelineFiles.Prepare(project);
        var document = TimelineFiles.Capture(file.Document);
        var selected = ProjectReferences.Children(document, document.Sequence).Select(t => t.Id)
            .Append(document.TimelineId).ToHashSet();
        var result = new List<CompositionUpdate>();
        foreach (var timeline in document.Timelines.Where(t => t.Variant is not null && selected.Contains(t.Id)))
        {
            var update = await CompositionVariants.CheckForExportAsync(file, timeline.Id, token).ConfigureAwait(false);
            if (update.Conflicts.Length > 0)
            {
                result.Add(update);
            }
        }
        return [.. result];
    }
}
