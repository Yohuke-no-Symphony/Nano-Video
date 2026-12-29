using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal sealed record VariantInput(ProjectDocument Document, TimelineDocument Current, TimelineDocument Baseline,
    TimelineDocument? Source, string SourceVersion, string? ValidVersion, Dictionary<Guid, Guid> Ids, bool Captured,
    string? RegisteredBase);
