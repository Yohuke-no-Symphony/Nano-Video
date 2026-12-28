using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

// 迁移副本保留旧版清单和原始侧文件，独立于自动备份轮换。媒体仍由工程引用。
internal sealed class ProjectUpgrade
{
    private readonly string root;
    private readonly string backup;
    private readonly Stack<Action> undo = [];

    internal ProjectUpgrade(ProjectFile file, int version)
    {
        root = file.DirectoryPath;
        backup = Path.Combine(root, "backup", $"v{version}-{DateTime.UtcNow:yyyyMMdd-HHmmss-fffffff}-{Guid.NewGuid():N}");
        AssetDisk.CheckPath(root, backup);
        var original = ProjectStore.Open(file.Path);
        foreach (var reference in original.Document.TimelineFiles.Concat(original.Document.GraphFiles))
        {
            if (reference.Revision is not null)
            {
                Copy(Path.Combine(root, reference.Path));
            }
        }
        foreach (var script in original.Document.Scripts)
        {
            if (script.Path is { } relative && !script.Missing && File.Exists(ScriptFiles.Resolve(original, relative)))
            {
                Copy(ScriptFiles.Resolve(original, relative));
            }
        }
        // 最后才使原清单可见，避免恢复入口读到尚未复制完的工程。
        Copy(file.Path);
    }

    private string Copy(string path)
    {
        AssetDisk.CheckPath(root, path);
        var destination = Path.Combine(backup, Path.GetRelativePath(root, path));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Copy(path, destination);
        return destination;
    }

    internal void Replace(string path, Action write)
    {
        AssetDisk.CheckPath(root, path);
        if (!File.Exists(path))
        {
            write();
            undo.Push(() => File.Delete(path));
            return;
        }
        var saved = Path.Combine(backup, Path.GetRelativePath(root, path));
        if (!File.Exists(saved))
        {
            Copy(path);
        }
        else if (TimelineFiles.Revision(path) != TimelineFiles.Revision(saved))
        {
            throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", path));
        }
        write();
        undo.Push(() =>
        {
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(saved, temp);
                File.Move(temp, path, true);
            }
            finally
            {
                File.Delete(temp);
            }
        });
    }

    internal void Moved(string source, string target) => undo.Push(() => File.Move(target, source));
    internal void Copied(string target) => undo.Push(() => File.Delete(target));

    internal void Rollback(Exception failure)
    {
        var errors = new List<Exception> { failure };
        while (undo.TryPop(out var restore))
        {
            try
            {
                restore();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                errors.Add(error);
            }
        }
        if (errors.Count > 1)
        {
            throw new AggregateException(backup, errors);
        }
    }
}
