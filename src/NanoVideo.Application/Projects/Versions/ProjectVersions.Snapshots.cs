using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    /// <summary>验证历史依赖并生成独立的只读设计副本。读取本身不授予执行脚本的权限。</summary>
    public async Task<VersionSnapshot> OpenAsync(string versionId, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var access = Access(write: false);
        var manifest = await ReadManifestAsync(versionId, token).ConfigureAwait(false);
        return await MaterializeAsync(manifest.Restore(), versionId, manifest.Dependencies, token).ConfigureAwait(false);
    }

    /// <summary>直接冻结当前设计供排队使用，无需建立长期版本或引用。</summary>
    public Task<VersionSnapshot> FreezeAsync(CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        return MaterializeAsync(VersionScope.Capture(project, token: token).Document, null, null, token);
    }

    /// <summary>按渲染器从活动材质变体解析的实际贴图依赖冻结队列快照。</summary>
    public Task<VersionSnapshot> FreezeAsync(Func<MaterialAsset, MaterialInstance[], IEnumerable<Guid>> activeTextures,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return MaterializeAsync(VersionScope.Capture(project, activeTextures, token).Document, null, null, token);
    }

    private async Task<VersionSnapshot> MaterializeAsync(ProjectDocument document, string? versionId,
        VersionDependency[]? dependencies, CancellationToken token)
    {
        var stored = dependencies?.ToDictionary(item => item.Id);
        var directory = Checked(Path.Combine(Folder("queue"), Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(directory);
        try
        {
            var inputs = new HashSet<string>(StringComparer.Ordinal) { project.Path };
            inputs.UnionWith(project.Document.Assets.Select(asset => Path.GetFullPath(asset.Path, project.DirectoryPath)));
            var media = new Dictionary<Guid, string>();
            foreach (var item in VersionSource.Enumerate(document))
            {
                token.ThrowIfCancellationRequested();
                if (item.Path.Length == 0 && item.Content is not null)
                {
                    if (stored is not null)
                    {
                        await CheckAsync(stored[item.Id], StoredPath(stored[item.Id]), token).ConfigureAwait(false);
                    }
                    continue;
                }
                var relative = item.SnapshotPath;
                var destination = AssetDisk.Resolve(directory, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                inputs.Add(Path.GetFullPath(item.Path, project.DirectoryPath));
                if (stored is null)
                {
                    await item.SaveAsync(project.DirectoryPath, destination, token).ConfigureAwait(false);
                }
                else
                {
                    var dependency = stored[item.Id];
                    var source = StoredPath(dependency);
                    if (!File.Exists(source))
                    {
                        throw new InvalidDataException(LanguageCatalog.Format(
                            dependency.Stored ? "VersionIntegrity" : "VersionExternalChanged", item.Path));
                    }
                    // 复制后校验任务真正持有的字节，防止检查外链和打开媒体之间发生替换。
                    await Task.Run(() => AssetCopy.Create(source, destination, token), token).ConfigureAwait(false);
                    await CheckAsync(dependency, destination, token).ConfigureAwait(false);
                }
                if (item.Kind == "Media")
                {
                    media.Add(item.Id, relative);
                }
            }
            var assets = document.Assets.Select(asset => asset with
            {
                Path = media[asset.Id], Linked = false, Alias = asset.Linked ? asset.Name : asset.Alias,
                Fingerprint = AssetDisk.Stamp(AssetDisk.Resolve(directory, media[asset.Id]))
            }).ToArray();
            var snapshot = new ProjectFile(Path.Combine(directory, "snapshot.nvproj"), document with { Assets = assets });
            AssetDatabase.ValidateIndex(snapshot, checkDisk: false);
            token.ThrowIfCancellationRequested();
            JsonFile.Write(snapshot.Path, snapshot.Document, overwrite: false);
            return new(snapshot, [.. inputs], versionId, project with { Document = document });
        }
        catch
        {
            Directory.Delete(Checked(directory), recursive: true);
            throw;
        }
    }
}
