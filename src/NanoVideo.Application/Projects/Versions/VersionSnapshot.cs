using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Project directory reserved for one preview or queued job. Released on completion, cancellation or failure.</summary>
public sealed class VersionSnapshot : IDisposable
{
    private readonly string directory;
    private readonly Dictionary<string, string> stamps;
    private readonly byte[] designHash;
    private bool disposed;

    internal VersionSnapshot(ProjectFile file, string[] inputs, string? versionId, ProjectFile origin, VersionFreezeProfile profile)
    {
        directory = file.DirectoryPath;
        File = file;
        Inputs = inputs;
        VersionId = versionId;
        Origin = origin;
        FreezeProfile = profile;
        stamps = VersionSource.Enumerate(file.Document).Where(item => item.Path.Length > 0)
            .Select(item => AssetDisk.Resolve(directory, item.Path)).ToDictionary(path => path, AssetDisk.Stamp);
        designHash = HashDesign();
    }

    public ProjectFile File { get; }
    public string[] Inputs { get; }
    public string? VersionId { get; }
    internal ProjectFile Origin { get; }
    public VersionFreezeProfile FreezeProfile { get; }

    public (long Started, long Frozen, bool? ScriptCacheHit) Preparation { get; private set; }

    /// <summary>Attach local diagnostics to the in-memory snapshot without changing the retained design.</summary>
    public void RecordPreparation(long started, bool? scriptCacheHit) =>
        Preparation = (started, Stopwatch.GetTimestamp(), scriptCacheHit);

    /// <summary>Checks queued copies and designs for changes. Rejects altered jobs before exporting or retaining them as the original version.</summary>
    public void Verify()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!designHash.AsSpan().SequenceEqual(HashDesign()))
        {
            throw new InvalidDataException(LanguageCatalog.Format("VersionIntegrity", File.Path));
        }
        foreach (var (path, stamp) in stamps)
        {
            AssetDisk.CheckPath(Origin.DirectoryPath, path);
            if (!System.IO.File.Exists(path) || AssetDisk.Stamp(path) != stamp)
            {
                throw new InvalidDataException(LanguageCatalog.Format("VersionIntegrity", path));
            }
        }
    }

    private byte[] HashDesign() => SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
        new VersionManifest(File.Document, File.Document.Graph, [])));

    public void Dispose()
    {
        if (!disposed && Directory.Exists(directory))
        {
            AssetDisk.CheckPath(Origin.DirectoryPath, directory);
            Directory.Delete(directory, recursive: true);
        }
        disposed = true;
    }
}
