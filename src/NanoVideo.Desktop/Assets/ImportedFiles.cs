using System.Security.Cryptography;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

// 撤销只移动本次导入实际写入的副本和元数据。重做从保留的副本取回原字节，绝不重新读取外部原件。
internal sealed class ImportedFiles
{
    private readonly string backup;
    private readonly Dictionary<string, (long Size, long Modified)> files = [];
    private readonly Dictionary<string, (long Size, long Modified)> replaced = [];
    private readonly string[] folders;
    private readonly Dictionary<string, byte[]> generated = [];
    private readonly Dictionary<string, byte[]> originalDigests = [];
    private readonly bool persistOnRestore;

    public ImportedFiles(ProjectFile file, IEnumerable<string> createdFiles, IEnumerable<string> createdDirectories,
        bool generatedDocuments = false, bool persistOnRestore = false)
    {
        this.persistOnRestore = generatedDocuments || persistOnRestore;
        backup = Path.Combine(file.DirectoryPath, "backup", $"undo-{Guid.NewGuid():N}");
        folders = createdDirectories.Select(Path.GetFullPath).OrderBy(path => path.Length).ToArray();
        RecordCopies(file, createdFiles, generatedDocuments);
    }

    public void RecordCopies(ProjectFile file, IEnumerable<string> createdFiles, bool generatedDocuments)
    {
        foreach (var path in createdFiles.Select(Path.GetFullPath).Concat(folders))
        {
            var relative = Path.GetRelativePath(file.DirectoryPath, path).Replace('\\', '/');
            AssetDisk.Resolve(file.DirectoryPath, relative);
            if (!Directory.Exists(path))
            {
                files[path] = ReadStamp(path);
            }
            if (File.Exists(path + ".meta"))
            {
                files[path + ".meta"] = ReadStamp(path + ".meta");
            }
        }
        // 工程保存会重写同一份合成。生成的文档按内容校验，媒体导入仍只读文件属性。
        if (generatedDocuments)
        {
            foreach (var path in files.Keys)
            {
                generated[path] = Digest(path);
            }
        }
    }

    public void PreservePrevious(ProjectFile file, ProjectAsset previous, AssetFileEdit transaction)
    {
        if (previous.Linked)
        {
            return;
        }
        AssetCatalog.VerifyBinding(file, previous);
        var path = AssetCatalog.Resolve(file, previous);
        PreserveOriginals(file, [path], transaction);
    }

    internal void PreserveOriginals(ProjectFile file, IEnumerable<string> paths, AssetFileEdit transaction,
        IReadOnlyDictionary<string, string>? reviewed = null)
    {
        foreach (var item in paths.SelectMany(path => new[] { path, path + ".meta" }))
        {
            if (reviewed is not null)
            {
                originalDigests[item] = Convert.FromHexString(reviewed[item]);
            }
            else if (!File.Exists(item))
            {
                continue;
            }
            replaced.Add(item, ReadStamp(item));
        }
        Move(file.DirectoryPath, transaction, replaced, true);
    }

    private void Move(string directory, AssetFileEdit transaction,
        Dictionary<string, (long Size, long Modified)> changes, bool store)
    {
        foreach (var (path, expected) in changes)
        {
            var stored = Path.Combine(backup, changes == replaced ? "previous" : "next", Path.GetRelativePath(directory, path));
            var (source, destination) = store ? (path, stored) : (stored, path);
            AssetDisk.CheckPath(directory, source);
            AssetDisk.CheckPath(directory, destination);
            var digests = changes == files ? generated : originalDigests;
            if (Path.Exists(destination) || !File.Exists(source) ||
                (digests.TryGetValue(path, out var digest)
                    ? !Digest(source).AsSpan().SequenceEqual(digest)
                    : ReadStamp(source) != expected))
            {
                throw new IOException(UiLanguage.Format("ProjectFileExternalChanges", Path.GetFileName(path)));
            }
            if (store)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            }
            transaction.MoveFile(source, destination);
        }
    }

    public ProjectFile Restore(ProjectFile project, bool undo)
    {
        var directory = project.DirectoryPath;
        foreach (var folder in folders)
        {
            AssetDisk.CheckPath(directory, folder);
            if (undo ? !Directory.Exists(folder) : Path.Exists(folder))
            {
                throw new IOException(UiLanguage.Format("ProjectFileExternalChanges", Path.GetFileName(folder)));
            }
        }
        using var transaction = new AssetFileEdit(directory);
        if (!undo)
        {
            foreach (var folder in folders)
            {
                transaction.CreateDirectory(Path.GetRelativePath(directory, folder).Replace('\\', '/'));
            }
        }
        // A reviewed overwrite uses the same path for both versions. Vacate that path before restoring the other copy.
        Move(directory, transaction, undo ? files : replaced, true);
        Move(directory, transaction, undo ? replaced : files, false);
        if (undo)
        {
            foreach (var folder in folders.Reverse())
            {
                transaction.RemoveEmptyDirectory(folder);
            }
        }
        if (persistOnRestore)
        {
            project = ProjectStore.Persist(project);
        }
        else
        {
            AssetDatabase.WriteMetadata(project);
        }
        transaction.Commit();
        return project;
    }

    private static byte[] Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return SHA256.HashData(stream);
    }

    private static (long Size, long Modified) ReadStamp(string path)
    {
        var info = new FileInfo(path);
        return (info.Length, info.LastWriteTimeUtc.Ticks);
    }
}
