using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

public static class ProjectStore
{
    public static ProjectFile Open(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (fullPath.EndsWith(".vmtimeline", StringComparison.OrdinalIgnoreCase))
        {
            return OpenTimeline(fullPath);
        }
        var document = JsonFile.Read<ProjectDocument>(fullPath);
        if (document.FormatVersion != ProjectDocument.CURRENT_VERSION)
        {
            throw new InvalidDataException($"不支持的工程版本 {document.FormatVersion}，原文件保持不变。");
        }

        var file = new ProjectFile(fullPath, document);
        if (document.TimelineFiles.Length != 0)
        {
            file = ScriptFiles.Load(TimelineFiles.Load(file));
        }
        return Validate(file);
    }

    private static ProjectFile OpenTimeline(string fullPath)
    {
        var folder = new FileInfo(fullPath).Directory;
        while (folder is not null && (folder.Name != "Timelines" || folder.Parent?.Name != "Assets"))
        {
            folder = folder.Parent;
        }
        var root = folder?.Parent?.Parent ?? throw new InvalidDataException("时间轴需放在工程的 Assets/Timelines 目录下。");
        var candidates = root.GetFiles("*.vmusic");
        if (candidates.Length != 1)
        {
            throw new InvalidDataException("请先选择时间轴所属的 .vmusic 工程。");
        }
        var file = Open(candidates[0].FullName);
        var relative = Path.GetRelativePath(root.FullName, fullPath).Replace('\\', '/');
        var timeline = file.Document.Timelines.FirstOrDefault(t => t.Path == relative)
            ?? throw new InvalidDataException("时间轴尚未登记，请打开所属工程并刷新资产。");
        return file with { Document = TimelineFiles.Activate(file.Document, timeline.Id) };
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
        _ = Persist(file);
    }

    public static ProjectFile Persist(ProjectFile file)
    {
        file = Validate(file);
        if (File.Exists(file.Path) && file.Document.TimelineFiles.Length == 0 &&
            JsonFile.Read<ProjectDocument>(file.Path).TimelineFiles.Length == 0)
        {
            Backup(file, 20);
        }
        file = AssetDisk.Materialize(file);
        file = TimelineFiles.Save(ScriptFiles.Save(file));
        // 主清单只保存文件引用，备份则包含全部时间轴与脚本的快照。
        var manifest = file.Document with
        {
            Timelines = [], Graphs = [], Graph = null, Scenes = [], MasterId = null,
            Range = new(), TrackIds = null, Export = new(),
            Scripts = file.Document.Scripts.Select(s => s.Path is null ? s : s with { Source = "" }).ToArray(),
            Assets = file.Document.Assets.Select(a => a with { OffsetSeconds = 0, MarchGroups = [], SuiteGroups = [] }).ToArray()
        };
        JsonFile.Write(file.Path, manifest);
        return file;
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
        var document = ScriptFiles.ForRestore(current.Document, restored.Document) with
        {
            TimelineFiles = current.Document.TimelineFiles,
            GraphFiles = current.Document.GraphFiles
        };
        return Validate(TimelineFiles.Prepare(current with { Document = document }));
    }
}
