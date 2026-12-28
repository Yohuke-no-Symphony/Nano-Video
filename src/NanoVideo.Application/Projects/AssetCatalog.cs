using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class AssetCatalog
{
    public static IEnumerable<string> BindingIssues(ProjectDocument document, bool includeUnassigned = false,
        Func<VisualNode, string>? nodeTitle = null)
    {
        var ids = document.Assets.Select(a => a.Id).ToHashSet();
        ids.UnionWith(ProjectReferences.LocalSources(document.Sequence));
        var instances = ProjectReferences.Effects(document.Sequence).Where(e => includeUnassigned || e.Enabled).ToArray();
        var bound = instances.SelectMany(e => e.Bindings).Where(pair => ids.Contains(pair.Value))
            .Select(pair => pair.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var nodes = includeUnassigned ? ProjectReferences.Nodes(document) : ProjectReferences.ActiveNodes(document);
        foreach (var node in nodes)
        {
            var kind = node.Kind switch
            {
                "Midi" => AssetKind.Midi,
                "Audio" => AssetKind.Audio,
                "Image" => AssetKind.Image,
                _ => (AssetKind?)null
            };
            if (kind is null)
            {
                continue;
            }
            if (node.AssetId is { } id && !document.Assets.Any(a => a.Id == id && SourceCompatibility.Accepts(kind.Value, a.Kind)))
            {
                yield return LanguageCatalog.Format("AssetBindingRemoved", nodeTitle?.Invoke(node) ?? node.Label);
            }
            else if (includeUnassigned && node.AssetId is null && !bound.Contains(node.Id.ToString("N")) &&
                !bound.Contains(node.Id.ToString()) && !document.Assets.Any(a =>
                a.Kind == kind && (kind != AssetKind.Audio || a.Id == document.MasterId)))
            {
                yield return LanguageCatalog.Format("AssetBindingMissing", nodeTitle?.Invoke(node) ?? node.Label);
            }
        }
        foreach (var clip in document.Sequence.Tracks.SelectMany(t => t.Clips))
        {
            if (clip.AssetId is { } id && !ids.Contains(id))
            {
                yield return LanguageCatalog.Format("AssetClipRemoved", clip.Name);
            }
        }
        foreach (var effect in instances)
        {
            foreach (var binding in effect.Bindings.Where(pair => effect.Sources(pair.Key).Any(source => !ids.Contains(source))))
            {
                yield return LanguageCatalog.Format("AssetSourceRemoved", binding.Key);
            }
        }
    }

    public static AssetKind Classify(string path) => Path.GetExtension(path).ToLowerInvariant() switch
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
        var kind = Classify(source);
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
