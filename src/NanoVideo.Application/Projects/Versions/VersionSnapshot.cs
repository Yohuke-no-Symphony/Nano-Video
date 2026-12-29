using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>单个预览或排队任务独占的工程目录。任务完成、取消或失败时释放。</summary>
public sealed class VersionSnapshot : IDisposable
{
    private readonly string directory;
    private readonly Dictionary<string, string> stamps;
    private readonly byte[] designHash;
    private bool disposed;

    internal VersionSnapshot(ProjectFile file, string[] inputs, string? versionId, ProjectFile origin)
    {
        directory = file.DirectoryPath;
        File = file;
        Inputs = inputs;
        VersionId = versionId;
        Origin = origin;
        stamps = VersionSource.Enumerate(file.Document).Where(item => item.Path.Length > 0)
            .Select(item => AssetDisk.Resolve(directory, item.Path)).ToDictionary(path => path, AssetDisk.Stamp);
        designHash = HashDesign();
    }

    public ProjectFile File { get; }
    public string[] Inputs { get; }
    public string? VersionId { get; }
    internal ProjectFile Origin { get; }

    /// <summary>检查等待期间的副本与设计，拒绝把已修改的任务作为原版本输出或保留。</summary>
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
