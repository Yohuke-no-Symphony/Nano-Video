namespace NanoVideo.Application.Projects;

internal sealed record PlannedWrite(string Source, string Destination, string Backup, string? Previous, string Revision, bool Relocation);
