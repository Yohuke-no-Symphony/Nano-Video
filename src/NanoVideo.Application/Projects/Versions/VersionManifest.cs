using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal sealed record VersionManifest(ProjectDocument Document, NodeGraph? ActiveGraph, VersionDependency[] Dependencies)
{
    internal ProjectDocument Restore() =>
        TimelineFiles.Activate(Document, Document.TimelineId) with { Graph = ActiveGraph };

    internal ProjectVersion Describe(string id) =>
        new(id, Document.TimelineId, Document.TimelineName, Dependencies);
}
