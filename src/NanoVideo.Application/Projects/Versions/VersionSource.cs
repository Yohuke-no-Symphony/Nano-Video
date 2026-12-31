using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal sealed record VersionSource(Guid Id, string Kind, string Path, object? Content = null, bool Embedded = false)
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
                _ when resource.IsFont => "Font",
                _ => "Resource"
            };
            yield return new(resource.Id, kind, resource.Path, resource.IsText ? resource.Source : null, resource.SubAsset is not null);
        }
        foreach (var asset in document.Assets)
        {
            yield return new(asset.Id, "Media", asset.Path);
        }
    }

    internal string? Original(string directory, ProjectDocument? working = null)
    {
        if (Kind == "Font" && working is not null && working.Resources.All(resource => resource.Id != Id) &&
            DefaultFonts.PathFor(Id) is { } bundled)
        {
            return bundled;
        }
        return Embedded || Path.Length == 0 && Content is not null ? null : AssetDisk.Resolve(directory, Path);
    }

    internal async Task SaveAsync(string directory, string destination, ProjectDocument? working, CancellationToken token)
    {
        var original = Original(directory, working);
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

    // In-memory designs can include unsaved keyframes and source code. If the disk copy matches, preserve its encoding, BOM and indentation.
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
                // The editor still holds the complete document snapshot. Reject corrupt external edits.
            }
        }
        return bytes;
    }
}
