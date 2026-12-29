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
                     compiledNodes is not null && effect.Material is null && compiledNodes(effect.GraphId).All(n => n.Id != nodeId)))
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

        return AssetDisk.Resolve(file.DirectoryPath, asset.Path);
    }

    public static bool IsProjectPath(ProjectFile file, string path)
    {
        var relative = Path.GetRelativePath(Path.Combine(file.DirectoryPath, "Assets"), path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
    }

    public static ProjectFile Import(ProjectFile file, string source, bool? link = null, Guid? preferredFolder = null) =>
        Import(file, source, out _, link, preferredFolder, default);

    public static ProjectFile Import(ProjectFile file, string source, out ProjectAsset imported, bool? link,
        Guid? preferredFolder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        source = Path.GetFullPath(source);
        var kind = CandidateKind(source);
        if (IsProjectPath(file, source))
        {
            // Finder 已经复制到项目中的文件保留实际位置，随行的 .meta 仍由同一轮扫描验证。
            var relative = AssetDisk.Relative(file, source);
            _ = AssetDisk.Resolve(file.DirectoryPath, relative);
            _ = Classify(source);
            var registered = AssetDatabase.Refresh(file, reloadDocuments: false);
            imported = registered.Document.Assets.FirstOrDefault(asset =>
                !asset.Linked && asset.Path.Equals(relative, StringComparison.OrdinalIgnoreCase))
                ?? throw AssetMetadata.Invalid(relative);
            return registered;
        }
        var asset = new ProjectAsset(Guid.NewGuid(), kind, source, true);
        var document = file.Document;
        var root = AssetFolders.Root;
        var folderId = preferredFolder is { } id && AssetFolders.RootOf(document, id) == root ? id : root;
        imported = Bind(file.DirectoryPath, asset, source, link ?? false, AssetFolders.RelativePath(document, folderId), token);
        document = document with { Assets = [.. document.Assets, imported] };
        return file with { Document = folderId == root ? document : AssetFolders.MoveAsset(document, imported.Id, folderId) };
    }

    public static ProjectAsset Bind(string directory, ProjectAsset asset, string source, bool link, string? folder = null,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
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

        var parent = folder ?? "Assets";
        var relative = AssetDisk.AvailablePath(directory, parent, Path.GetFileName(source));
        var destination = AssetDisk.Resolve(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        AssetCopy.Create(source, destination, token);
        try
        {
            var fingerprint = AssetDisk.Stamp(destination);
            AssetMetadata.Ensure(directory, destination, asset.Id, "Media");
            return asset with { Path = relative, Linked = false, Fingerprint = fingerprint };
        }
        catch
        {
            File.Delete(destination);
            throw;
        }
    }

    public static void VerifyBinding(ProjectFile file, ProjectAsset asset)
    {
        if (asset.Linked)
        {
            return;
        }
        var path = Resolve(file, asset);
        AssetMetadata.Check(file.DirectoryPath, path, asset.Id, "Media");
        if (File.Exists(path) && asset.Fingerprint is { } stamp && AssetDisk.Stamp(path) != stamp)
        {
            throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", asset.Name));
        }
    }

    public static ProjectFile Collect(ProjectFile file, CancellationToken token = default)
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
        var assets = file.Document.Assets.ToArray();
        var created = new List<ProjectAsset>();
        try
        {
            for (var i = 0; i < assets.Length; i++)
            {
                var asset = assets[i];
                if (!asset.Linked)
                {
                    continue;
                }
                var folder = AssetFolders.RelativePath(file.Document, AssetFolders.FolderOf(file.Document, asset));
                assets[i] = Bind(file.DirectoryPath, asset, asset.Path, false, folder, token);
                created.Add(assets[i]);
            }
            token.ThrowIfCancellationRequested();
            return file with { Document = file.Document with { Assets = assets } };
        }
        catch
        {
            foreach (var asset in created)
            {
                var path = Resolve(file, asset);
                File.Delete(path + ".meta");
                File.Delete(path);
            }
            throw;
        }
    }
}
