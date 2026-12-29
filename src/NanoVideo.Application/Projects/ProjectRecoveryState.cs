namespace NanoVideo.Application.Projects;

internal sealed record ProjectRecoveryState(string[] Targets, string[] Committed, string[] Restored, string[] Remaining);
