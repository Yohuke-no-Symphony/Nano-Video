using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

internal sealed record VersionSource(Guid Id, string Kind, string Path, object? Content = null, bool Linked = false)
{
    private static readonly JsonSerializerOptions json = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() }
    };

    internal static IEnumerable<VersionSource> Enumerate(ProjectDocument document)
    {
        foreach (var timeline in document.Timelines)
        {
            yield return new(timeline.Id, "Timeline", timeline.Path, timeline);
        }
        foreach (var graph in document.Graphs)
        {
            var nodes = graph.Graph.Nodes.Select(node => node.ScriptId.HasValue ? node with { Source = "" } : node).ToArray();
            yield return new(graph.Id, "Graph", graph.Path, graph with { Graph = graph.Graph with { Nodes = nodes } });
        }
        foreach (var script in document.Scripts)
        {
            yield return new(script.Id, script.Kind == "Shader" ? "Shader" : "Script", script.Path ?? "", script.Source);
        }
        foreach (var resource in document.Resources)
        {
            var kind = resource.Extension switch
            {
                ".nvstyle" => "TextStyle",
                ".nvmat" => "Material",
                ".hlsli" => "Include",
                ".ttf" or ".otf" or ".ttc" or ".otc" => "Font",
                _ => "Resource"
            };
            yield return new(resource.Id, kind, resource.Path, resource.IsText ? resource.Source : null);
        }
        foreach (var asset in document.Assets)
        {
            yield return new(asset.Id, "Media", asset.Path, Linked: asset.Linked);
        }
    }

    internal string? Original(string directory)
    {
        if (Linked)
        {
            return System.IO.Path.IsPathFullyQualified(Path) ? Path :
                throw new InvalidDataException(LanguageCatalog.Format("ProjectInvalidFileLocation", Path));
        }
        return Path.Length == 0 && Content is not null ? null : AssetDisk.Resolve(directory, Path);
    }

    internal string SnapshotPath => Linked ? $"Assets/.linked/{Id:N}{System.IO.Path.GetExtension(Path)}" : Path;

    internal async Task SaveAsync(string directory, string destination, CancellationToken token)
    {
        var original = Original(directory);
        if (Content is null)
        {
            if (original is null || !File.Exists(original))
            {
                throw VersionScope.Missing(Path);
            }
            await Task.Run(() => AssetCopy.Create(original, destination, token), token).ConfigureAwait(false);
            return;
        }
        var bytes = await BytesAsync(original, token).ConfigureAwait(false);
        await using var stream = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 4096, useAsync: true);
        await stream.WriteAsync(bytes, token).ConfigureAwait(false);
    }

    // 内存设计可能含有尚未保存的键帧和源码。若磁盘版本与它一致，则连同原编码、BOM 和缩进一起保留。
    internal async Task<byte[]> BytesAsync(string? path, CancellationToken token)
    {
        var disk = path is not null && File.Exists(path)
            ? await File.ReadAllBytesAsync(path, token).ConfigureAwait(false) : null;
        if (Content is string source)
        {
            if (disk is not null)
            {
                using var reader = new StreamReader(new MemoryStream(disk, writable: false), Encoding.UTF8);
                if (reader.ReadToEnd() == source)
                {
                    return disk;
                }
            }
            return Encoding.UTF8.GetBytes(source);
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(Content, json);
        if (disk is not null)
        {
            try
            {
                using var previous = JsonDocument.Parse(disk);
                using var current = JsonDocument.Parse(bytes);
                if (JsonElement.DeepEquals(previous.RootElement, current.RootElement))
                {
                    return disk;
                }
            }
            catch (JsonException)
            {
                // 编辑器仍持有完整的文档快照，损坏的外部编辑不能替换它。
            }
        }
        return bytes;
    }
}
