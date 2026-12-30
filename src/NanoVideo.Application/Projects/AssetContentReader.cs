using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

// Worker 只传 ID 和范围。解析实体路径必须从宿主持有的工程文件取，冻结后不得回查源工程。
internal sealed class AssetContentReader
{
    private readonly ProjectFile file;
    private readonly Func<string, AssetMediaInfo>? mediaProbe;
    private readonly CancellationToken token;
    private readonly Dictionary<Guid, VersionSource> sources;
    private readonly Dictionary<Guid, AssetInfo> items;
    private readonly Dictionary<Guid, object> objects;
    private readonly ConcurrentDictionary<Guid, string> stamps = new();
    private readonly ConcurrentDictionary<(Guid Id, bool Typed), Lazy<byte[]>> contents = new();
    private readonly ConcurrentDictionary<Guid, Lazy<string>> hashes = new();
    private readonly ConcurrentDictionary<Guid, Lazy<AssetMediaInfo>> probes = new();

    internal AssetContentReader(ProjectFile file, AssetDirectory directory, Func<string, AssetMediaInfo>? mediaProbe,
        CancellationToken token)
    {
        this.file = file;
        this.mediaProbe = mediaProbe;
        this.token = token;
        sources = VersionSource.Enumerate(file.Document).ToDictionary(item => item.Id);
        items = directory.Assets.ToDictionary(item => item.Id);
        objects = new();
        foreach (var asset in file.Document.Assets)
        {
            if (items.TryGetValue(asset.Id, out var item))
            {
                objects.Add(asset.Id, new ProjectAsset(asset.Id, asset.Kind, item.Path ?? "", item.Linked, asset.OffsetSeconds)
                {
                    Alias = item.Name
                });
            }
        }
        foreach (var script in file.Document.Scripts)
        {
            objects.Add(script.Id, script);
        }
        foreach (var resource in file.Document.Resources)
        {
            objects.Add(resource.Id, resource);
            if (!resource.Missing && !resource.IsText && items.ContainsKey(resource.Id))
            {
                token.ThrowIfCancellationRequested();
                var path = AssetDisk.Resolve(file.DirectoryPath, resource.Path);
                if (File.Exists(path))
                {
                    stamps[resource.Id] = AssetDisk.Stamp(path);
                }
            }
        }
    }

    internal AssetReadResult Read(AssetReadRequest request)
    {
        token.ThrowIfCancellationRequested();
        var id = request.Id;
        var item = items[id];
        if (!sources.TryGetValue(id, out var source))
        {
            throw new InvalidDataException(LanguageCatalog.Format("VersionDependencyMissing", item.Path ?? item.Name));
        }
        if (request.Kind == AssetReadKind.Typed)
        {
            var bytes = Content(source, true);
            return Slice(bytes, request);
        }
        if (source.Content is not null)
        {
            if (request.Kind == AssetReadKind.MediaInfo)
            {
                throw TypeMismatch();
            }
            var bytes = Content(source, false);
            return request.Kind switch
            {
                AssetReadKind.Length => new(Length: bytes.LongLength),
                AssetReadKind.Hash => new(Hash: hashes.GetOrAdd(id, _ => new(() =>
                    Convert.ToHexString(SHA256.HashData(bytes)))).Value),
                _ => Slice(bytes, request)
            };
        }
        if (request.Kind == AssetReadKind.Bytes &&
            (source.Linked || item.Linked || item.Type is AssetType.Audio or AssetType.Video))
        {
            throw TypeMismatch();
        }

        try
        {
            var path = source.Original(file.DirectoryPath)!;
            if (!source.Linked)
            {
                AssetMetadata.Check(file.DirectoryPath, path, id, source.Kind == "Media" ? "Media" : "Resource");
            }
            EnsureCurrent(id, path);
            var result = ReadFile(path, item, request);
            EnsureCurrent(id, path);
            return result;
        }
        catch (Exception error) when ((source.Linked || item.Linked) && error is IOException or InvalidDataException)
        {
            // 外链文件系统异常通常包含绝对路径，脚本与 MCP 只接收工程显示名。
            throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", item.Name));
        }
        catch (UnauthorizedAccessException) when (source.Linked || item.Linked)
        {
            throw new UnauthorizedAccessException(item.Name);
        }
    }

    private byte[] Content(VersionSource source, bool typed) =>
        contents.GetOrAdd((source.Id, typed), _ => new(() =>
        {
            if (typed)
            {
                return JsonSerializer.SerializeToUtf8Bytes(objects.GetValueOrDefault(source.Id) ?? source.Content!);
            }
            // 与版本冻结复用内容生成规则，保留未保存的设计、未改动文件的原缩进和编码。
            return source.BytesAsync(source.Original(file.DirectoryPath), token).GetAwaiter().GetResult();
        })).Value;

    private static AssetReadResult Slice(byte[] bytes, AssetReadRequest request)
    {
        var start = (int)Math.Min(request.Offset, bytes.Length);
        return new(bytes.AsSpan(start, Math.Min(request.Count, bytes.Length - start)).ToArray(), bytes.LongLength);
    }

    private void EnsureCurrent(Guid id, string path)
    {
        var stamp = AssetDisk.Stamp(path);
        if (stamps.GetOrAdd(id, stamp) != stamp)
        {
            throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", items[id].Name));
        }
    }

    private AssetReadResult ReadFile(string path, AssetInfo item, AssetReadRequest request)
    {
        if (request.Kind == AssetReadKind.MediaInfo)
        {
            if (mediaProbe is null || item.Type is not (AssetType.Audio or AssetType.Image or AssetType.Midi or AssetType.Video))
            {
                throw TypeMismatch();
            }
            return new(MediaInfo: probes.GetOrAdd(item.Id, _ => new(() => mediaProbe(path))).Value);
        }
        if (request.Kind == AssetReadKind.Hash)
        {
            return new(Hash: hashes.GetOrAdd(item.Id, _ => new(() =>
            {
                using var stream = File.OpenRead(path);
                return Convert.ToHexString(SHA256.HashDataAsync(stream, token).AsTask().GetAwaiter().GetResult());
            })).Value);
        }
        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (request.Kind == AssetReadKind.Length)
        {
            return new(Length: input.Length);
        }
        var length = input.Length;
        var data = new byte[(int)Math.Clamp(length - request.Offset, 0, request.Count)];
        if (data.Length > 0)
        {
            input.Position = request.Offset;
            input.ReadExactly(data);
        }
        return new(data, length);
    }

    private static NotSupportedException TypeMismatch() => new(LanguageCatalog.Get("AssetRelinkTypeMismatch"));
}
