using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export.Worker;

internal sealed record ExportRequest(int Version, Guid JobId, string ProjectPath, ProjectDocument Snapshot,
    NodeGraph? ActiveGraph, string TemporaryPath, bool Trusted, string? LanguageId = null)
{
    public Dictionary<Guid, string> FontHashes { get; init; } = [];

    public long? FrameIndex { get; init; }

    public VideoExportSettings? Settings { get; init; }

    internal const int PROTOCOL_VERSION = 4;

    internal ProjectDocument Restore()
    {
        if (Version != PROTOCOL_VERSION || Snapshot.FormatVersion != ProjectDocument.CURRENT_VERSION ||
            JobId == Guid.Empty || !Path.IsPathFullyQualified(ProjectPath) ||
            !Path.IsPathFullyQualified(TemporaryPath) || FrameIndex < 0 ||
            (FrameIndex.HasValue ? Settings is not null || !Path.GetExtension(TemporaryPath).Equals(".png", StringComparison.OrdinalIgnoreCase) :
                !VideoContainers.IsVideo(TemporaryPath)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportWorkerInvalidRequest"));
        }
        Settings?.Validate(TemporaryPath);
        var resources = Snapshot.Resources.ToArray();
        for (var i = 0; i < resources.Length; i++)
        {
            var item = resources[i];
            if (!FontHashes.TryGetValue(item.Id, out var expected))
            {
                continue;
            }
            var path = Path.Combine(Path.GetDirectoryName(TemporaryPath)!, $"{item.Id:N}.font");
            using var stream = File.OpenRead(path);
            if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)) != expected)
            {
                throw new InvalidDataException(LanguageCatalog.Format("ExportAssetChanged", item.Path));
            }
            resources[i] = item with { FrozenPath = path };
        }
        var active = Snapshot.Timelines.Single(t => t.Id == Snapshot.TimelineId);
        return Snapshot with
        {
            Resources = resources, Sequence = active.Sequence, Graph = ActiveGraph, TimelineName = active.Name, MasterId = active.MasterId,
            Width = active.Width, Height = active.Height, FrameRate = active.FrameRate,
            Range = active.Range, Export = active.Export
        };
    }
}
