using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export.Worker;

internal sealed record ExportRequest(int Version, Guid JobId, string ProjectPath, ProjectDocument Snapshot,
    NodeGraph? ActiveGraph, string TemporaryPath, bool Trusted)
{
    internal const int PROTOCOL_VERSION = 1;

    internal ProjectDocument Restore()
    {
        if (Version != PROTOCOL_VERSION || JobId == Guid.Empty || !Path.IsPathFullyQualified(ProjectPath) ||
            !Path.IsPathFullyQualified(TemporaryPath))
        {
            throw new InvalidDataException("导出任务版本或路径无效。");
        }
        var active = Snapshot.Timelines.Single(t => t.Id == Snapshot.TimelineId);
        return Snapshot with
        {
            Sequence = active.Sequence, Graph = ActiveGraph, TimelineName = active.Name, MasterId = active.MasterId,
            Width = active.Width, Height = active.Height, FrameRate = active.FrameRate,
            Range = active.Range, Export = active.Export
        };
    }
}
