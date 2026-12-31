using System.Security.Cryptography;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

// Undo moves only the new copies and metadata. Redo restores the retained bytes without reading the external source.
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
        bool generatedDocuments = false)
    {
        persistOnRestore = generatedDocuments;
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
        // Saving rewrites composition files. Verify generated documents by content and imported media by file attributes.
        if (generatedDocuments)
        {
            foreach (var path in files.Keys)
            {
                generated[path] = Digest(path);
            }
        }
    }

    internal void PreserveUpdates(ProjectFile file, ProjectWritePlan plan)
    {
        // The write plan owns its staging area until the publish callback returns.
        foreach (var path in plan.ReplacedAssets)
        {
            var previous = plan.GetBackupPath(path) ?? throw new IOException(path);
            var stored = Path.Combine(backup, "previous", Path.GetRelativePath(file.DirectoryPath, path));
            AssetDisk.CheckPath(file.DirectoryPath, stored);
            Directory.CreateDirectory(Path.GetDirectoryName(stored)!);
            File.Copy(previous, stored);
            originalDigests.Add(path, Digest(stored));
            replaced.Add(path, ReadStamp(stored));
            generated.Add(path, Digest(path));
            files.Add(path, ReadStamp(path));
        }
    }

    public void PreservePrevious(ProjectFile file, ProjectAsset previous, AssetFileEdit transaction)
    {
        AssetCatalog.VerifyBinding(file, previous);
        var path = AssetCatalog.Resolve(file, previous);
        PreserveOriginals(file, [path], transaction);
    }

    // The originals still go to the system trash. Keep independent copies for project undo.
    internal void RetainDeleted(ProjectFile file, IEnumerable<ProjectResource> resources, AssetFileEdit transaction)
    {
        foreach (var resource in resources)
        {
            var original = AssetDisk.Resolve(file.DirectoryPath, resource.Path);
            foreach (var path in new[] { original, original + ".meta" })
            {
                var stored = StoredPath(file.DirectoryPath, path, previous: true);
                AssetDisk.CheckPath(file.DirectoryPath, stored);
                Directory.CreateDirectory(Path.GetDirectoryName(stored)!);
                transaction.CopyFile(path, stored);
                var digest = Digest(stored);
                if (path == original && Convert.ToHexString(digest) != resource.Revision)
                {
                    throw new IOException(UiLanguage.Format("ProjectFileExternalChanges", resource.Path));
                }
                originalDigests.Add(path, digest);
                replaced.Add(path, ReadStamp(stored));
            }
        }
    }

    private string StoredPath(string directory, string path, bool previous) =>
        Path.Combine(backup, previous ? "previous" : "next", Path.GetRelativePath(directory, path));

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
            var stored = StoredPath(directory, path, changes == replaced);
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
            // File references describe the outgoing version. Advance only the files verified and restored by this transaction.
            if (originalDigests.Count > 0)
            {
                var document = project.Document;
                FileReference RestoreRevision(FileReference reference)
                {
                    var path = AssetDisk.Resolve(directory, reference.Path);
                    return originalDigests.ContainsKey(path) && (undo ? originalDigests : generated).TryGetValue(path, out var hash)
                        ? reference with { Revision = Convert.ToHexString(hash) } : reference;
                }
                project = project with
                {
                    Document = document with
                    {
                        GraphFiles = document.GraphFiles.Select(RestoreRevision).ToArray(),
                        TimelineFiles = document.TimelineFiles.Select(RestoreRevision).ToArray()
                    }
                };
            }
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
