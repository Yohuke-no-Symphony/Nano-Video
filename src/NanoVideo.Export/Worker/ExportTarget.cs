using NanoVideo.Localization;

namespace NanoVideo.Export.Worker;

/// <summary>Records the destination and its file state at selection time. Freezing, queueing and committing must use the same record.</summary>
public sealed class ExportTarget
{
    private readonly FileVersion? original;

    public ExportTarget(string path) : this(path, null)
    {
    }

    public static ExportTarget Frame(string path, long index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return new(path, index);
    }

    private ExportTarget(string path, long? index)
    {
        FrameIndex = index;
        FullPath = Path.GetFullPath(path);
        if ((index.HasValue ? !Path.GetExtension(FullPath).Equals(".png", StringComparison.OrdinalIgnoreCase) :
                !VideoContainers.IsVideo(FullPath)) ||
            Directory.Exists(FullPath) || new FileInfo(FullPath).LinkTarget is not null)
        {
            throw new InvalidDataException(LanguageCatalog.Get(index.HasValue ? "ExportInvalidFramePath" : "ExportInvalidPath"));
        }
        ResolvedPath = ResolvePath(FullPath);
        ResourcePath = Key(ResolvedPath);
        original = FileVersion.Capture(FullPath);
    }

    public string FullPath { get; }
    public long? FrameIndex { get; }
    public bool Exists => original.HasValue;
    public string ResourcePath { get; }
    internal string ResolvedPath { get; }
    internal static StringComparer Comparer => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public void Verify()
    {
        if (Directory.Exists(FullPath) || new FileInfo(FullPath).LinkTarget is not null ||
            !Comparer.Equals(ResourcePath, Key(ResolvePath(FullPath))) || original != FileVersion.Capture(FullPath))
        {
            throw new IOException(LanguageCatalog.Get("ExportTargetChanged"));
        }
    }

    public bool IsWithin(string directory)
    {
        var folder = Path.TrimEndingDirectorySeparator(Key(ResolvePath(Path.GetFullPath(directory))));
        return ResourcePath.Length > folder.Length && ResourcePath[folder.Length] == Path.DirectorySeparatorChar &&
            Comparer.Equals(ResourcePath[..folder.Length], folder);
    }

    internal bool Matches(string input) => Comparer.Equals(Key(FullPath), Key(input)) ||
        Comparer.Equals(ResourcePath, Key(ResolvePath(input)));

    // APFS accepts precomposed and decomposed forms of the same name. Normalize comparison keys only and use actual paths for file operations.
    private static string Key(string path) => OperatingSystem.IsMacOS() ? path.Normalize() : path;

    private static string ResolvePath(string path)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget is not null && file.ResolveLinkTarget(true) is { } target)
        {
            file = new(target.FullName);
        }
        var suffix = file.Name;
        for (var parent = file.Directory; parent is not null; parent = parent.Parent)
        {
            if (parent.LinkTarget is not null && parent.ResolveLinkTarget(true) is DirectoryInfo resolved)
            {
                parent = resolved;
            }
            if (parent.Parent is null)
            {
                return Path.Combine(parent.FullName, suffix);
            }
            suffix = Path.Combine(parent.Name, suffix);
        }
        return file.FullName;
    }
}
