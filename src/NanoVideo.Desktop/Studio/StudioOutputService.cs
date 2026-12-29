using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;

namespace NanoVideo.Desktop.Studio;

internal sealed class StudioOutputService(StudioController studio, ProjectFile snapshot)
{
    private readonly Guid projectId = studio.ProjectId;
    private readonly long generation = studio.TrustGeneration;

    internal long Revision { get; } = studio.Revision;
    internal bool Trusted { get; } = studio.OutputTrusted;
    internal bool SessionCurrent => !studio.Closing && studio.ProjectId == projectId &&
        studio.TrustGeneration == generation && studio.OutputTrusted == Trusted;

    public static ProjectFile Select(StudioController studio, Guid timelineId)
    {
        var file = studio.File ?? throw new InvalidOperationException();
        return file with { Document = ProjectEditPlan.Select(file.Document, timelineId) };
    }

    public Task<VersionSnapshot> FreezeAsync(string? versionId, CancellationToken token) =>
        VersionExport.FreezeAsync(snapshot, Trusted, versionId, token);

    public void CheckBeforeStart()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            if (!SessionCurrent)
            {
                throw new OperationCanceledException();
            }
        });
    }

    public static bool ShouldRetain(VersionSnapshot frozen) =>
        frozen.VersionId is null && frozen.File.Document.Timelines.Any(t => t.Variant is not null);

    public Task<ProjectVersion> RetainAsync(VersionSnapshot frozen, CancellationToken token) =>
        new ProjectVersions(snapshot).RetainOutputAsync(frozen, token);
}
