using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public sealed class ProjectRecoveryException(string directory, IReadOnlyList<string> paths, Exception? cause,
    IReadOnlyList<string>? committed = null, IReadOnlyList<string>? restored = null)
    : IOException(LanguageCatalog.Format("ProjectRecoveryRequired", directory), cause)
{
    public string RecoveryDirectory { get; } = directory;
    public IReadOnlyList<string> AffectedPaths { get; } = paths;
    public IReadOnlyList<string> CommittedPaths { get; } = committed ?? [];
    public IReadOnlyList<string> RestoredPaths { get; } = restored ?? [];
}
