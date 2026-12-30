namespace NanoVideo.Application.Library;

public sealed record AssetPackageItem(Guid Id, string Path, string Kind, Guid[] Dependencies, bool IsRoot, long Length);
