using NanoVideo.Localization;

namespace NanoVideo.Export.Worker;

internal sealed class ExportDestination : IDisposable
{
    private readonly ExportTarget destination;
    private readonly string staging;
    private readonly Dictionary<string, FileVersion?> inputs;
    private readonly HashSet<string> protectedPaths;

    internal ExportDestination(string path, IEnumerable<string> assets, bool overwrite, Guid jobId,
        IEnumerable<string>? protectedInputs = null) : this(new ExportTarget(path), assets, overwrite, jobId, protectedInputs)
    {
    }

    internal ExportDestination(ExportTarget target, IEnumerable<string> assets, bool overwrite, Guid jobId,
        IEnumerable<string>? protectedInputs = null)
    {
        destination = target;
        var comparer = ExportTarget.Comparer;
        inputs = assets.Select(Path.GetFullPath).Distinct(comparer).ToDictionary(p => p, FileVersion.Capture, comparer);
        // Source projects may change while queued. Never write output over the original media.
        protectedPaths = inputs.Keys.Concat(protectedInputs?.Select(Path.GetFullPath) ?? []).ToHashSet(comparer);
        CheckDestination();
        if (destination.Exists && !overwrite)
        {
            throw new IOException(LanguageCatalog.Get("ExportFileExists"));
        }
        staging = Path.Combine(Path.GetDirectoryName(destination.ResolvedPath)!, $".nanovideo-{jobId:N}");
        Directory.CreateDirectory(staging);
    }

    private void CheckDestination()
    {
        if (protectedPaths.Any(destination.Matches))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportWouldOverwriteAsset"));
        }
        destination.Verify();
    }

    internal string TemporaryPath => Path.Combine(staging, "result" + Path.GetExtension(destination.FullPath).ToLowerInvariant());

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
        token.ThrowIfCancellationRequested();
        enterCommit?.Invoke();
        CheckDestination();
        File.Move(TemporaryPath, destination.ResolvedPath, destination.Exists);
    }

    public void Dispose()
    {
        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, true);
        }
    }
}
