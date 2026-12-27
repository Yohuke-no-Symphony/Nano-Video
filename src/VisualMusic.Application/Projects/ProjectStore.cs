using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

public static class ProjectStore
{
    public static ProjectFile Open(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var document = JsonFile.Read<ProjectDocument>(fullPath);
        if (document.FormatVersion != ProjectDocument.CURRENT_VERSION)
        {
            throw new InvalidDataException($"不支持的工程版本 {document.FormatVersion}，原文件保持不变。");
        }

        return Validate(new(fullPath, document));
    }

    private static ProjectFile Validate(ProjectFile file)
    {
        var assets = file.Document.Assets;
        if (assets is null || assets.Any(a => a.Id == Guid.Empty || !double.IsFinite(a.OffsetSeconds)) ||
            assets.DistinctBy(a => a.Id).Count() != assets.Length)
        {
            throw new InvalidDataException("素材标识或时间偏移无效。");
        }

        if (file.Document.MasterId is { } master && !assets.Any(a => a.Id == master && a.Kind == AssetKind.Audio))
        {
            throw new InvalidDataException("找不到指定的主音轨。");
        }

        foreach (var asset in assets)
        {
            _ = AssetCatalog.Resolve(file, asset);
        }
        return file with { Document = AssetFolders.Prune(file.Document) };
    }

    public static void Save(ProjectFile file)
    {
        JsonFile.Write(file.Path, Validate(file).Document);
    }

    public static string Backup(ProjectFile file, int keep)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(keep);
        var folder = Path.Combine(file.DirectoryPath, "backup");
        var path = Path.Combine(folder, $"snapshot-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}.vmusic");
        JsonFile.Write(path, Validate(file).Document, false);
        foreach (var old in Directory.EnumerateFiles(folder, "snapshot-*.vmusic").OrderDescending().Skip(keep))
        {
            File.Delete(old);
        }
        return path;
    }

    public static ProjectFile Restore(ProjectFile current, string backupPath)
    {
        var restored = current with { Document = JsonFile.Read<ProjectDocument>(backupPath) };
        if (restored.Document.FormatVersion != ProjectDocument.CURRENT_VERSION)
        {
            throw new InvalidDataException("备份版本不受支持。");
        }
        return Validate(restored);
    }
}
