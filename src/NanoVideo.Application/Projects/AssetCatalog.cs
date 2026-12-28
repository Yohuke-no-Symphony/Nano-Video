using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class AssetCatalog
{
    public static IEnumerable<string> BindingIssues(ProjectDocument document, bool includeUnassigned = false,
        Func<VisualNode, string>? nodeTitle = null, Func<Guid, VisualNode[]>? compiledNodes = null)
    {
        var assets = document.Assets.ToDictionary(a => a.Id);
        var tracks = document.Sequence.Tracks.Where(t => t.Kind == TrackKind.Standard).Select(t => t.Id).ToHashSet();
        var clips = document.Sequence.Tracks.SelectMany(t => t.Clips).ToDictionary(c => c.Id);
        var ids = ProjectReferences.LocalSources(document.Sequence).Concat(assets.Keys).ToHashSet();
        var mediaInputs = new HashSet<(Guid Instance, Guid Node)>();
        foreach (var (instance, node) in ProjectReferences.Inputs(document, includeUnassigned, compiledNodes))
        {
            if (SourceResolver.InputKind(node) is not { } kind)
            {
                continue;
            }
            if (instance is not null)
            {
                mediaInputs.Add((instance.Id, node.Id));
            }
            var sources = SourceResolver.Resolve(instance, node);
            var label = nodeTitle?.Invoke(node) ?? node.Label;
            if (sources.Length == 0)
            {
                if (includeUnassigned && !(kind == AssetKind.Image && node.Kind is "GraphInput" or "EffectInput"))
                {
                    yield return LanguageCatalog.Format("AssetBindingMissing", label);
                }
                continue;
            }
            foreach (var id in sources)
            {
                if (!ids.Contains(id))
                {
                    yield return LanguageCatalog.Format("AssetBindingRemoved", label);
                }
                else if (!tracks.Contains(id) &&
                    !(clips.TryGetValue(id, out var clip) && SourceCompatibility.Accepts(kind, clip)) &&
                    !(assets.TryGetValue(id, out var asset) && SourceCompatibility.Accepts(kind, asset.Kind)))
                {
                    yield return label + " · " + LanguageCatalog.Get("SequenceInvalidInputSource");
                }
            }
        }
        foreach (var clip in clips.Values)
        {
            if (clip.AssetId is { } id && !assets.ContainsKey(id))
            {
                yield return LanguageCatalog.Format("AssetClipRemoved", clip.Name);
            }
        }
        foreach (var effect in ProjectReferences.Effects(document.Sequence).Where(e => includeUnassigned || e.Enabled))
        {
            foreach (var key in effect.Bindings.Keys)
            {
                // 非媒体绑定（标记、画面焦点等）只需检查引用是否仍在时间线中。
                if (Guid.TryParse(key, out var nodeId) &&
                    (mediaInputs.Contains((effect.Id, nodeId)) ||
                     compiledNodes is not null && compiledNodes(effect.GraphId).All(n => n.Id != nodeId)))
                {
                    continue;
                }
                if (effect.Sources(key).Any(source => !ids.Contains(source)))
                {
                    yield return LanguageCatalog.Format("AssetSourceRemoved", key);
                }
            }
        }
    }

    public static AssetKind Classify(string path)
    {
        var kind = CandidateKind(path);
        if (kind != AssetKind.Midi || !Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase))
        {
            return kind;
        }
        using var stream = File.OpenRead(path);
        try
        {
            using var document = JsonDocument.Parse(stream);
            if (EventScoreFormat.Matches(document.RootElement))
            {
                return kind;
            }
        }
        catch (JsonException)
        {
            // 资产刷新可能恰逢其他程序正在写入 JSON 文件，等待下次刷新再识别。
        }
        throw new NotSupportedException(LanguageCatalog.Format("AssetImportUnsupported", Path.GetFileName(path)));
    }

    /// <summary>拖动预览只判断可能的类型，导入和重新链接时再实际识别内容。</summary>
    public static AssetKind CandidateKind(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mid" or ".midi" or ".json" => AssetKind.Midi,
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" => AssetKind.Image,
        ".mp4" or ".mov" or ".m4v" or ".mkv" or ".webm" or ".avi" or ".ts" or ".m2ts" or ".mpg" or ".mpeg" => AssetKind.Video,
        ".wav" or ".flac" or ".mp3" or ".m4a" or ".aac" or ".ogg" or ".aiff" or ".opus" => AssetKind.Audio,
        _ => throw new NotSupportedException(LanguageCatalog.Format("AssetImportUnsupported", Path.GetFileName(path)))
    };

    public static string Resolve(ProjectFile file, ProjectAsset asset)
    {
        if (asset.Linked)
        {
            return asset.Path;
        }

        var fullPath = Path.GetFullPath(asset.Path.Replace('\\', '/'), file.DirectoryPath);
        var relative = Path.GetRelativePath(file.DirectoryPath, fullPath);
        if (Path.IsPathRooted(asset.Path) || Path.IsPathRooted(relative) || relative == ".." ||
            relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetPathOutsideProject"));
        }
        return fullPath;
    }

    public static ProjectFile Import(ProjectFile file, string source, bool? link = null, Guid? preferredFolder = null)
    {
        var kind = CandidateKind(source);
        var asset = new ProjectAsset(Guid.NewGuid(), kind, Path.GetFullPath(source), true);
        var document = file.Document;
        var root = AssetFolders.DefaultRoot(kind);
        var folderId = preferredFolder is { } id && AssetFolders.RootOf(document, id) == root ? id : root;
        asset = Bind(file.DirectoryPath, asset, source, link ?? kind == AssetKind.Audio,
            AssetFolders.RelativePath(document, folderId));
        document = document with { Assets = [.. document.Assets, asset] };
        return file with { Document = folderId == root ? document : AssetFolders.MoveAsset(document, asset.Id, folderId) };
    }

    public static ProjectAsset Bind(string directory, ProjectAsset asset, string source, bool link, string? folder = null)
    {
        if (!File.Exists(source))
        {
            throw new FileNotFoundException(LanguageCatalog.Format("AssetRelinkMissing", source), source);
        }
        if (asset.Kind != Classify(source))
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetRelinkTypeMismatch"));
        }
        if (link)
        {
            return asset with { Path = Path.GetFullPath(source), Linked = true };
        }

        var parent = folder ?? AssetFolders.MediaDirectory(asset.Kind);
        var relative = Path.Combine(parent, Path.GetFileName(source));
        var destination = Path.Combine(directory, relative);
        for (var index = 2; File.Exists(destination); index++)
        {
            relative = Path.Combine(parent, $"{Path.GetFileNameWithoutExtension(source)} {index}{Path.GetExtension(source)}");
            destination = Path.Combine(directory, relative);
        }
        AssetDisk.CheckPath(directory, destination);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(source, destination);
        return asset with { Path = relative.Replace('\\', '/'), Linked = false };
    }

    public static ProjectFile Collect(ProjectFile file)
    {
        var linked = file.Document.Assets.Where(asset => asset.Linked).ToArray();
        foreach (var asset in linked)
        {
            if (!File.Exists(asset.Path))
            {
                throw new FileNotFoundException(LanguageCatalog.Format("AssetRelinkBeforeCollect",
                    asset.Name), asset.Path);
            }
        }
        var assets = file.Document.Assets.Select(asset => asset.Linked
            ? Bind(file.DirectoryPath, asset, asset.Path, false,
                AssetFolders.RelativePath(file.Document, AssetFolders.FolderOf(file.Document, asset)))
            : asset).ToArray();
        return file with { Document = file.Document with { Assets = assets } };
    }
}
