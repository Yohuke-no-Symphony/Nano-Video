using NanoVideo.Localization;

namespace NanoVideo.Export.Worker;

internal sealed class ExportDestination : IDisposable
{
    private readonly string destination;
    private readonly FileVersion? original;
    private readonly string staging;
    private readonly Dictionary<string, FileVersion?> inputs;
    private readonly HashSet<string> protectedPaths;

    internal ExportDestination(string path, IEnumerable<string> assets, bool overwrite, Guid jobId,
        IEnumerable<string>? protectedInputs = null)
    {
        destination = Path.GetFullPath(path);
        if (!string.Equals(Path.GetExtension(destination), ".mp4", StringComparison.OrdinalIgnoreCase) ||
            Directory.Exists(destination) || new FileInfo(destination).LinkTarget is not null)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportInvalidPath"));
        }
        var comparer = StringComparer.OrdinalIgnoreCase;
        inputs = assets.Select(Path.GetFullPath).Distinct(comparer).ToDictionary(p => p, FileVersion.Capture, comparer);
        // 原工程文件允许在队列等待期间继续编辑，但输出不能写回原素材路径。
        protectedPaths = inputs.Keys.Concat(protectedInputs?.Select(Path.GetFullPath) ?? []).ToHashSet(comparer);
        CheckDestination();
        original = FileVersion.Capture(destination);
        if (original.HasValue && !overwrite)
        {
            throw new IOException(LanguageCatalog.Get("ExportFileExists"));
        }
        staging = Path.Combine(Path.GetDirectoryName(destination)!, $".nanovideo-{jobId:N}");
        Directory.CreateDirectory(staging);
    }

    private void CheckDestination()
    {
        var resolved = ResolvePath(destination);
        if (protectedPaths.Contains(destination) ||
            protectedPaths.Any(input => protectedPaths.Comparer.Equals(resolved, ResolvePath(input))))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportWouldOverwriteAsset"));
        }
    }

    internal string TemporaryPath => Path.Combine(staging, "result.mp4");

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

    internal void Commit(long expectedBytes, CancellationToken token, Action? enterCommit = null)
    {
        var file = new FileInfo(TemporaryPath);
        if (expectedBytes <= 0 || !file.Exists || file.LinkTarget is not null || file.Length != expectedBytes)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportResultInvalid"));
        }
        foreach (var (path, version) in inputs)
        {
            if (version != FileVersion.Capture(path))
            {
                throw new IOException(LanguageCatalog.Format("ExportAssetChanged", path));
            }
        }
        if (original != FileVersion.Capture(destination))
        {
            throw new IOException(LanguageCatalog.Get("ExportTargetChanged"));
        }
        CheckDestination();
        token.ThrowIfCancellationRequested();
        enterCommit?.Invoke();
        File.Move(TemporaryPath, destination, original.HasValue);
    }

    public void Dispose()
    {
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, true);
        }
    }
}
