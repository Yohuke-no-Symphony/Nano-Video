using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal sealed record TimelineHistoryEntry(Guid Id, ProjectDocument Document, string? Action, bool Suspended = false);
