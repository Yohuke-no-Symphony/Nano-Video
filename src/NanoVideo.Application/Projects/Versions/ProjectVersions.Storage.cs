using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    private string IndexPath => Checked(Path.Combine(root, "references.json"));

    private string Checked(string path)
    {
        AssetDisk.CheckPath(project.DirectoryPath, path);
        return path;
    }

    private string Folder(string name)
    {
        var directory = Checked(Path.Combine(root, name));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private FileStream Access(bool write)
    {
        Directory.CreateDirectory(Checked(root));
        var path = Checked(Path.Combine(root, "index.lock"));
        try
        {
            return new(path, FileMode.OpenOrCreate, write ? FileAccess.ReadWrite : FileAccess.Read,
                write ? FileShare.None : FileShare.Read);
        }
        catch (IOException error)
        {
            throw new IOException(LanguageCatalog.Get("VersionBusy"), error);
        }
    }

    private Dictionary<string, string> ReadReferences()
    {
        var entries = File.Exists(IndexPath) ? JsonFile.Read<Dictionary<string, string>>(IndexPath) : [];
        if (entries.Any(entry => string.IsNullOrWhiteSpace(entry.Key) || !IsDigest(entry.Value)))
        {
            throw Invalid(IndexPath);
        }
        return entries;
    }

    private string ManifestPath(string id) =>
        IsDigest(id) ? Checked(Path.Combine(Folder("manifests"), id + ".json")) : throw Invalid(id);

    private string ObjectPath(string hash) =>
        IsDigest(hash) ? Checked(Path.Combine(Folder("objects"), hash + ".blob")) : throw Invalid(hash);

    private string StoredPath(VersionDependency item) => item.Stored ? ObjectPath(item.Hash) : item.Path;

    private static bool IsDigest(string value) => value is { Length: 64 } &&
        value.All(character => character is >= '0' and <= '9' or >= 'A' and <= 'F');

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static async Task<(string Hash, long Length)> InspectAsync(string path, CancellationToken token)
    {
        await using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 4096, FileOptions.SequentialScan | FileOptions.Asynchronous);
        var length = input.Length;
        var modified = File.GetLastWriteTimeUtc(input.SafeFileHandle);
        var hash = await SHA256.HashDataAsync(input, token).ConfigureAwait(false);
        var current = new FileInfo(path);
        if (current.Length != length || current.LastWriteTimeUtc != modified)
        {
            throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", path));
        }
        return (Convert.ToHexString(hash), length);
    }

    private async Task<VersionDependency> CaptureAsync(VersionSource item, bool copyLinked,
        List<string> created, string? frozenDirectory, CancellationToken token)
    {
        var stored = !item.Linked || copyLinked;
        var directory = frozenDirectory ?? project.DirectoryPath;
        // 以冻结时的路径和链接方式写清单，以任务实际持有的文件取字节。原工程可能已被修改或移走。
        var source = frozenDirectory is not null && item.Path.Length > 0
            ? item with { Path = item.SnapshotPath, Content = null, Linked = false } : item;
        var path = stored ? Path.Combine(Folder("objects"), $"{Guid.NewGuid():N}.tmp") : source.Original(directory)!;
        try
        {
            if (stored)
            {
                await source.SaveAsync(directory, path, token).ConfigureAwait(false);
            }
            else if (!File.Exists(path))
            {
                throw VersionScope.Missing(item.Path);
            }
            var (hash, length) = await InspectAsync(path, token).ConfigureAwait(false);
            var dependency = new VersionDependency(item.Id, item.Kind, item.Path, hash, length, item.Linked, stored);
            if (stored)
            {
                var destination = ObjectPath(hash);
                if (File.Exists(destination))
                {
                    await CheckAsync(dependency, destination, token).ConfigureAwait(false);
                }
                else
                {
                    File.Move(path, destination);
                    created.Add(destination);
                }
            }
            return dependency;
        }
        finally
        {
            if (stored)
            {
                File.Delete(path);
            }
        }
    }

    private static async Task CheckAsync(VersionDependency item, string path, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(path) || await InspectAsync(path, token).ConfigureAwait(false) != (item.Hash, item.Length))
        {
            throw new InvalidDataException(LanguageCatalog.Format(item.Stored ? "VersionIntegrity" : "VersionExternalChanged", item.Path));
        }
    }

    private static async Task PublishAsync(string path, byte[] data, CancellationToken token)
    {
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                bufferSize: 4096, useAsync: true))
            {
                await file.WriteAsync(data, token).ConfigureAwait(false);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private string ExistingManifest(string id)
    {
        var path = ManifestPath(id);
        return File.Exists(path) ? path : throw new InvalidDataException(LanguageCatalog.Format("VersionMissing", id));
    }

    private VersionManifest ReadManifest(string id) =>
        Decode(id, File.ReadAllBytes(ExistingManifest(id)));

    private async Task<VersionManifest> ReadManifestAsync(string id, CancellationToken token) =>
        Decode(id, await File.ReadAllBytesAsync(ExistingManifest(id), token).ConfigureAwait(false));

    private static VersionManifest Decode(string id, byte[] bytes)
    {
        if (Digest(bytes) != id)
        {
            throw new InvalidDataException(LanguageCatalog.Format("VersionIntegrity", id));
        }
        try
        {
            var manifest = JsonSerializer.Deserialize<VersionManifest>(bytes);
            if (manifest?.Document is not { FormatVersion: ProjectDocument.CURRENT_VERSION } || manifest.Dependencies is null)
            {
                throw Invalid(id);
            }
            var document = manifest.Restore();
            var expected = VersionSource.Enumerate(document).ToDictionary(source => source.Id);
            foreach (var item in manifest.Dependencies)
            {
                if (item is null || item.Id == Guid.Empty || !expected.Remove(item.Id, out var source) ||
                    item.Kind != source.Kind || item.Path != source.Path || item.Linked != source.Linked ||
                    !item.Stored && !item.Linked || item.Linked && !Path.IsPathFullyQualified(item.Path) ||
                    item.Length < 0 || !IsDigest(item.Hash))
                {
                    throw Invalid(id);
                }
            }
            if (expected.Count != 0)
            {
                throw Invalid(id);
            }
            CompositionGraph.Validate(document);
            return manifest;
        }
        catch (Exception error) when (error is JsonException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidDataException(LanguageCatalog.Format("VersionInvalid", id), error);
        }
    }
}
