using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

public static class AssetCatalog
{
    public static IEnumerable<string> BindingIssues(ProjectDocument document, bool includeUnassigned = false)
    {
        foreach (var node in document.Graph?.Nodes ?? [])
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
            if (node.AssetId is { } id && !document.Assets.Any(a => a.Id == id && a.Kind == kind))
            {
                yield return $"「{node.Label}」引用的素材已移除，请在节点属性中重新绑定。";
            }
            else if (includeUnassigned && node.AssetId is null && !document.Assets.Any(a =>
                a.Kind == kind && (kind != AssetKind.Audio || a.Id == document.MasterId)))
            {
                yield return $"「{node.Label}」尚未绑定素材。";
            }
        }
        foreach (var scene in document.Scenes)
        {
            if (scene.ImageId is { } id && !document.Assets.Any(a => a.Id == id && a.Kind == AssetKind.Image))
            {
                yield return $"「{scene.Title}」引用的曲绘已移除，请在场景与镜头中重新绑定。";
            }
        }
    }

    public static AssetKind Classify(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mid" or ".midi" or ".json" => AssetKind.Midi,
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" => AssetKind.Image,
        ".wav" or ".flac" or ".mp3" or ".m4a" or ".aac" or ".ogg" or ".aiff" or ".opus" => AssetKind.Audio,
        _ => throw new NotSupportedException($"无法导入 {Path.GetFileName(path)}")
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
            throw new InvalidDataException("工程内素材路径超出工程目录。");
        }
        return fullPath;
    }

    public static ProjectFile Import(ProjectFile file, string source, bool? link = null)
    {
        var kind = Classify(source);
        var asset = new ProjectAsset(Guid.NewGuid(), kind, Path.GetFullPath(source), true);
        asset = Bind(file.DirectoryPath, asset, source, link ?? kind == AssetKind.Audio);
        var document = file.Document;
        return file with
        {
            Document = document with
            {
                Assets = [.. document.Assets, asset],
                TrackIds = document.TrackIds is null || kind == AssetKind.Image
                    ? document.TrackIds : [.. document.TrackIds, asset.Id],
                MasterId = document.MasterId ?? (kind == AssetKind.Audio ? asset.Id : null)
            }
        };
    }

    public static ProjectAsset Bind(string directory, ProjectAsset asset, string source, bool link, string? folder = null)
    {
        if (!File.Exists(source))
        {
            throw new FileNotFoundException($"素材不存在，请重新定位 {source}", source);
        }
        if (asset.Kind != Classify(source))
        {
            throw new InvalidDataException("所选文件与原素材类型不同。");
        }
        if (link)
        {
            return asset with { Path = Path.GetFullPath(source), Linked = true };
        }

        var parent = folder ?? (asset.Kind == AssetKind.Image ? "Assets/Visual" : "Assets/Audio");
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
                throw new FileNotFoundException($"需先重新定位 {asset.Name}", asset.Path);
            }
        }
        var assets = file.Document.Assets.Select(asset => asset.Linked
            ? Bind(file.DirectoryPath, asset, asset.Path, false,
                AssetFolders.RelativePath(file.Document, AssetFolders.FolderOf(file.Document, asset)))
            : asset).ToArray();
        return file with { Document = file.Document with { Assets = assets } };
    }
}
