using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Variants;

internal sealed class OutputVersionViewModel
{
    internal OutputVersionViewModel(ProjectDocument document, VariantRefresh output, ProjectVersion? version,
        ProjectDocument? stored, int references, string? problem, bool exporting)
    {
        Name = document.TimelineName;
        Exporting = exporting;
        Issues = [.. output.Conflicts.Select(update => new VariantTarget(update.VariantId,
            UiLanguage.Format("VersionImpacts", update.Current.Name, update.Conflicts.Length))),
            .. output.Failures.Select(failure => new VariantTarget(failure.VariantId,
                UiLanguage.Format("VariantFailure", Target(failure.VariantId), failure.Message)))];
        Affected = string.Join("  ·  ", output.Conflicts.SelectMany(c => c.AffectedTimelineIds).Distinct().Select(Target));
        CanResolve = output.Conflicts.Length > 0;
        TargetId = output.Conflicts.FirstOrDefault()?.VariantId ?? output.Failures.FirstOrDefault()?.VariantId;
        CanCopyLinked = document.Assets.Any(item => item.Linked);
        VersionId = version?.Id;
        Description = problem is not null ? UiLanguage.Format("VersionUnavailable", problem) : UiLanguage.Get("VersionEmpty");
        if (version is not null && stored is not null)
        {
            Format = $"{stored.TimelineName}   ·   {stored.Width} × {stored.Height}    " +
                $"{stored.FrameRate.Numerator / (double)stored.FrameRate.Denominator:0.###} fps   ·   " +
                (stored.Export.Hevc ? "HEVC" : "H.264");
            var bytes = version.Dependencies.Where(item => item.Stored).DistinctBy(item => item.Hash).Sum(item => item.Length);
            var linked = version.Dependencies.Count(item => !item.Stored);
            var icons = AssetIcons.ProjectFiles(stored).ToDictionary(file => file.Id, file => file.Icon);
            foreach (var asset in stored.Assets)
            {
                icons[asset.Id] = AssetIcons.Media(asset);
            }
            Dependencies = version.Dependencies.Select(item => new OutputDependency(item, icons.GetValueOrDefault(item.Id, "File"))).ToArray();
            if (problem is null)
            {
                Description = UiLanguage.Format("VersionVerified", Dependencies.Length, references, OutputDependency.FormatSize(bytes));
                CanExport = exporting;
            }
            LinkNote = linked > 0 ? UiLanguage.Format("VersionLinkNote", linked) : "";
        }

        string Target(Guid id) => document.Timelines.FirstOrDefault(t => t.Id == id)?.Name ?? document.TimelineName;
    }

    public string Name { get; }
    public string Title => UiLanguage.Get(Exporting ? "VersionReview" : "VersionManage").TrimEnd('…');
    public string Dismiss => UiLanguage.Get(Exporting ? "Cancel" : "Close");
    public string? VersionId { get; }
    public string ShortId => VersionId is null ? "" : VersionId[..12];
    public string Description { get; }
    public string Format { get; } = "";
    public string LinkNote { get; } = "";
    public string Affected { get; }
    public VariantTarget[] Issues { get; }
    public OutputDependency[] Dependencies { get; } = [];
    public bool HasDependencies => Dependencies.Length != 0;
    public bool HasIssues => Issues.Length != 0;
    public bool HasAffected => Affected.Length != 0;
    public bool HasVersion => VersionId is not null;
    public bool ShowWarning => LinkNote.Length > 0;
    public bool CanRetain => !Exporting && !HasIssues;
    public bool CanCopyLinked { get; }
    public bool CopyLinked { get; set; }
    public bool CanExport { get; }
    public bool CanResolve { get; }
    public bool CanRepair => HasIssues && !CanResolve || Exporting && !CanExport;
    public bool Exporting { get; }
    public Guid? TargetId { get; }

    internal static async Task<OutputVersionViewModel> InspectAsync(ProjectFile file, VariantRefresh output, bool exporting,
        bool trusted, CancellationToken token)
    {
        var versions = new ProjectVersions(file);
        ProjectVersion? version = null;
        ProjectDocument? stored = null;
        var count = 0;
        string? failure = null;
        try
        {
            if (versions.ValidVersion() is { } id)
            {
                version = await versions.VerifyAsync(id, token);
                if (version.TimelineId != file.Document.TimelineId)
                {
                    throw new InvalidDataException(UiLanguage.Format("VersionWrongTimeline", id));
                }
                stored = await versions.ReadAsync(id, token);
                count = versions.References().Values.Count(item => item == id);
                if (exporting && !trusted && (NanoVideo.Pipeline.ScriptSources.Enumerate(stored).Any() ||
                    NanoVideo.Pipeline.ScriptSources.Enumerate(file.Document).Any()))
                {
                    failure = UiLanguage.Get("ExportTrustScripts");
                }
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            failure = error.Message;
        }
        return new(file.Document, output, version, stored, count, failure, exporting);
    }
}
