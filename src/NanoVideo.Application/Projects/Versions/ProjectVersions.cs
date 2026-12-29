using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>工程独立版本库。清单和对象由内容寻址，具名引用和变体基线会自动保留版本。</summary>
public sealed partial class ProjectVersions
{
    private readonly ProjectFile project;
    private readonly string root;

    public ProjectVersions(ProjectFile project)
    {
        this.project = project with { Path = Path.GetFullPath(project.Path) };
        root = Path.Combine(this.project.DirectoryPath, "versions");
    }

    /// <summary>保留活动合成和传递依赖。成功写完所有字节后才原子切换引用。</summary>
    public async Task<ProjectVersion> SaveAsync(string reference, bool copyLinked = false, CancellationToken token = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        token.ThrowIfCancellationRequested();
        var source = VersionScope.Capture(project, token: token);
        return await SaveDesignAsync(reference, source.Document, copyLinked, null, token).ConfigureAwait(false);
    }

    private async Task<ProjectVersion> SaveDesignAsync(string reference, ProjectDocument document, bool copyLinked,
        string? frozenDirectory, CancellationToken token, CompositionUpdate? update = null)
    {
        using var access = Access(write: true);
        var references = ReadReferences();
        var dependencies = new List<VersionDependency>();
        var created = new List<string>();
        try
        {
            foreach (var item in VersionSource.Enumerate(document))
            {
                token.ThrowIfCancellationRequested();
                var dependency = await CaptureAsync(item, copyLinked, created, frozenDirectory, token).ConfigureAwait(false);
                dependencies.Add(dependency);
            }
            var manifest = new VersionManifest(document, document.Graph, [.. dependencies]);
            var data = JsonSerializer.SerializeToUtf8Bytes(manifest);
            var id = Digest(data);
            if (update is not null)
            {
                ValidateUpdate(update, references, id);
            }
            var path = ManifestPath(id);
            if (File.Exists(path))
            {
                _ = await ReadManifestAsync(id, token).ConfigureAwait(false);
            }
            else
            {
                await PublishAsync(path, data, token).ConfigureAwait(false);
                created.Add(path);
            }
            token.ThrowIfCancellationRequested();
            references[reference] = id;
            JsonFile.Write(IndexPath, references);
            return manifest.Describe(id);
        }
        catch
        {
            foreach (var path in created)
            {
                File.Delete(path);
            }
            throw;
        }
    }

    /// <summary>仅读取保存的设计用于差异计算。路径指向原位置，渲染前使用 OpenAsync 固定字节。</summary>
    public async Task<ProjectDocument> ReadAsync(string versionId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var access = Access(write: false);
        return (await ReadManifestAsync(versionId, token).ConfigureAwait(false)).Restore();
    }

    public async Task<ProjectVersion> DescribeAsync(string versionId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var access = Access(write: false);
        return (await ReadManifestAsync(versionId, token).ConfigureAwait(false)).Describe(versionId);
    }

    public async Task<ProjectVersion> VerifyAsync(string versionId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var access = Access(write: false);
        var manifest = await ReadManifestAsync(versionId, token).ConfigureAwait(false);
        foreach (var item in manifest.Dependencies)
        {
            await CheckAsync(item, StoredPath(item), token).ConfigureAwait(false);
        }
        return manifest.Describe(versionId);
    }

    public IReadOnlyDictionary<string, string> References()
    {
        if (!Directory.Exists(root))
        {
            return new Dictionary<string, string>();
        }
        using var access = Access(write: false);
        return ReadReferences();
    }

    public void Retain(string reference, string versionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        using var access = Access(write: true);
        _ = ReadManifest(versionId);
        var references = ReadReferences();
        references[reference] = versionId;
        JsonFile.Write(IndexPath, references);
    }

    public bool Release(string reference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);
        using var access = Access(write: true);
        var references = ReadReferences();
        if (!references.Remove(reference))
        {
            return false;
        }
        JsonFile.Write(IndexPath, references);
        return true;
    }

    /// <summary>显式回收无引用清单和对象。可额外传入撤销历史仍在使用的版本。</summary>
    public VersionCleanup Collect(IEnumerable<string>? retainedVersions = null)
    {
        using var access = Access(write: true);
        return CollectCore(ReadReferences(), retainedVersions, false);
    }

    private VersionCleanup CollectCore(Dictionary<string, string> references, IEnumerable<string>? retainedVersions,
        bool updateIndex)
    {
        var versions = references.Values.ToHashSet(StringComparer.Ordinal);
        versions.UnionWith(retainedVersions ?? []);
        versions.UnionWith(Bases(project.Document));
        var objects = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>(versions);
        while (pending.TryDequeue(out var id))
        {
            // 任一被保留清单无法解析时，不能推断其依赖已不再使用。
            var manifest = ReadManifest(id);
            objects.UnionWith(manifest.Dependencies.Where(item => item.Stored).Select(item => item.Hash));
            foreach (var basis in Bases(manifest.Document).Where(versions.Add))
            {
                pending.Enqueue(basis);
            }
        }
        if (updateIndex)
        {
            JsonFile.Write(IndexPath, references);
        }
        long bytes = 0;
        var removed = RemoveUnused("manifests", ".json", versions);
        var blobs = RemoveUnused("objects", ".blob", objects);
        return new(removed, blobs, bytes);

        int RemoveUnused(string folder, string extension, HashSet<string> keep)
        {
            var count = 0;
            foreach (var path in Directory.EnumerateFiles(Folder(folder), "*" + extension))
            {
                var hash = Path.GetFileNameWithoutExtension(path);
                if (!IsDigest(hash) || keep.Contains(hash) || Path.GetExtension(path) != extension)
                {
                    continue;
                }
                AssetDisk.CheckPath(project.DirectoryPath, path);
                bytes += new FileInfo(path).Length;
                File.Delete(path);
                count++;
            }
            return count;
        }
    }

    private static InvalidDataException Invalid(string value) => new(LanguageCatalog.Format("VersionInvalid", value));
}
