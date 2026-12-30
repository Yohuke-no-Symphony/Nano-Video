namespace NanoVideo.Application.Library;

public sealed record AssetImportItem(Guid Id, string Path, string Kind, Guid[] Dependencies, long Length,
    string? ExistingPath, string TargetPath, AssetImportAction Suggested, AssetImportAction[] Actions,
    Guid[] MissingDependencies, string[] AffectedPaths);
