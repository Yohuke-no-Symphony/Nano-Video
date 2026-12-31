using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed class AssetFileEdit(string directory, bool trackMetadata = false) : IDisposable
{
    private readonly Stack<Action> undo = [];
    private readonly string staging = Path.Combine(directory, $".NanoVideo-{Guid.NewGuid():N}");

    public void RecordMetadata(string path) => undo.Push(() => File.Delete(path));

    public ProjectResource[] SaveResources(ProjectFile file)
    {
        // A later failure in the enclosing move/copy must also restore any rewritten container.
        using var plan = ProjectWritePlan.PrepareResources(file);
        var originals = new List<(string Path, byte[]? Bytes)>();
        var result = plan.Commit(afterPublish: _ =>
        {
            foreach (var path in plan.Paths)
            {
                originals.Add((path, plan.GetBackupPath(path) is { } backup ? File.ReadAllBytes(backup) : null));
            }
        });
        foreach (var (path, bytes) in originals)
        {
            if (bytes is null)
            {
                RecordMetadata(path);
            }
            else
            {
                undo.Push(() => File.WriteAllBytes(path, bytes));
            }
        }
        return result.Document.Resources;
    }

    public void Promote(string relative)
    {
        var source = AssetDisk.Resolve(directory, relative);
        if (Directory.Exists(source))
        {
            foreach (var entry in Directory.GetFileSystemEntries(source))
            {
                Move(entry, Path.Combine(Path.GetDirectoryName(source)!, Path.GetFileName(entry)));
            }
        }
        Transfer(relative, null);
    }

    public void CreateDirectory(string relative)
    {
        var path = AssetDisk.Resolve(directory, relative);
        if (!Directory.Exists(path))
        {
            ProjectWritePlan.CheckRecovery(directory, path);
            Directory.CreateDirectory(path);
            undo.Push(() =>
            {
                if (!trackMetadata)
                {
                    File.Delete(path + ".meta");
                }
                Directory.Delete(path);
            });
        }
    }

    public void Transfer(string from, string? to)
    {
        var source = AssetDisk.Resolve(directory, from);
        var destination = to is null ? Path.Combine(staging, from) : AssetDisk.Resolve(directory, to);
        if (to is null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        }
        AssetDisk.CheckPath(directory, source + ".meta");
        AssetDisk.CheckPath(directory, destination + ".meta");
        if (Path.Exists(source))
        {
            Move(source, destination);
        }
        if (File.Exists(source + ".meta"))
        {
            Move(source + ".meta", destination + ".meta");
        }
    }

    public void RemoveEmptyDirectory(string path)
    {
        AssetDisk.CheckPath(directory, path);
        ProjectWritePlan.CheckRecovery(directory, path);
        Directory.Delete(path, recursive: false);
        undo.Push(() => Directory.CreateDirectory(path));
    }

    public void CopyFile(string source, string target)
    {
        AssetDisk.CheckPath(directory, source);
        AssetDisk.CheckPath(directory, target);
        AssetDisk.CheckPath(directory, target + ".meta");
        ProjectWritePlan.CheckRecovery(directory, source, target);
        if (Path.Exists(target) || Path.Exists(target + ".meta"))
        {
            throw new IOException(UiLanguage.Get("AssetFileExists"));
        }
        AssetCopy.Create(source, target);
        undo.Push(() =>
        {
            File.Delete(target);
            if (!trackMetadata)
            {
                File.Delete(target + ".meta");
            }
        });
    }

    public void MoveFile(string source, string target)
    {
        if (!File.Exists(source))
        {
            throw new IOException(UiLanguage.Format("ProjectFileExternalChanges", Path.GetFileName(source)));
        }
        Move(source, target);
    }

    private void Move(string source, string target)
    {
        AssetDisk.CheckPath(directory, source);
        AssetDisk.CheckPath(directory, target);
        ProjectWritePlan.CheckRecovery(directory, source, target);
        if (source != target && source.Equals(target, StringComparison.OrdinalIgnoreCase))
        {
            var temporary = Path.Combine(Path.GetDirectoryName(source)!, $".{Guid.NewGuid():N}.tmp");
            Move(source, temporary);
            Move(temporary, target);
            return;
        }
        if (Path.Exists(target))
        {
            throw new IOException(UiLanguage.Get("AssetFileExists"));
        }
        if (Directory.Exists(source))
        {
            Directory.Move(source, target);
            undo.Push(() => Directory.Move(target, source));
        }
        else
        {
            File.Move(source, target);
            undo.Push(() => File.Move(target, source));
        }
    }

    public void Rewrite(string relative, string previous, string source)
    {
        var path = AssetDisk.Resolve(directory, relative);
        ProjectWritePlan.CheckRecovery(directory, path);
        if (!File.Exists(path) || File.ReadAllText(path) != previous)
        {
            throw new IOException(UiLanguage.Format("ProjectFileExternalChanges", relative));
        }
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllText(temporary, source);
            File.Move(temporary, path, true);
            undo.Push(() => File.WriteAllText(path, previous));
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public void RestoreGenerated(string relative, string? source, bool create)
    {
        var path = AssetDisk.Resolve(directory, relative);
        var meta = path + ".meta";
        AssetDisk.CheckPath(directory, meta);
        ProjectWritePlan.CheckRecovery(directory, path, meta);
        if (create)
        {
            if (Path.Exists(path) || Path.Exists(meta))
            {
                throw new IOException(UiLanguage.Get("AssetFileExists"));
            }
            if (source is null)
            {
                CreateDirectory(relative);
                return;
            }
            using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            undo.Push(() =>
            {
                File.Delete(path);
                if (!trackMetadata)
                {
                    File.Delete(meta);
                }
            });
            output.Write(System.Text.Encoding.UTF8.GetBytes(source));
            return;
        }

        // Undo only unchanged files created in this session. Remove empty directories only, without recursion.
        var metadata = File.ReadAllBytes(meta);
        if (source is null)
        {
            Directory.Delete(path);
            undo.Push(() => Directory.CreateDirectory(path));
        }
        else
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(source);
            if (!File.ReadAllBytes(path).SequenceEqual(bytes))
            {
                throw new IOException(UiLanguage.Format("ProjectFileExternalChanges", relative));
            }
            File.Delete(path);
            undo.Push(() => File.WriteAllBytes(path, bytes));
        }
        File.Delete(meta);
        undo.Push(() => File.WriteAllBytes(meta, metadata));
    }

    public void Commit()
    {
        if (Directory.Exists(staging))
        {
            SystemTrash.Send(staging);
        }
        undo.Clear();
    }

    public void Dispose()
    {
        while (undo.TryPop(out var revert))
        {
            revert();
        }
        if (Directory.Exists(staging) && !Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Any())
        {
            Directory.Delete(staging, true);
        }
    }
}
