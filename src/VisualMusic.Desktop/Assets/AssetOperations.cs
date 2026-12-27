using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Assets;

internal static class AssetOperations
{
    public static ProjectDocument Apply(ProjectFile file, ProjectDocument next)
    {
        var old = file.Document;
        var directory = file.DirectoryPath;
        foreach (var item in old.Folders)
        {
            if (next.Folders.Any(f => f.Id == item.Id))
            {
                continue;
            }
            var source = Path.Combine(directory, AssetFolders.RelativePath(old, item.Id));
            AssetDisk.CheckPath(directory, source);
            if (Directory.Exists(source))
            {
                var entries = Directory.GetFileSystemEntries(source);
                var parent = Path.GetDirectoryName(source)!;
                if (entries.Any(path => Path.Exists(Path.Combine(parent, Path.GetFileName(path)))))
                {
                    throw new IOException("上级目录已有同名文件，无法移除该目录。");
                }
                foreach (var path in entries)
                {
                    Move(path, Path.Combine(parent, Path.GetFileName(path)));
                }
                Directory.Delete(source);
            }
        }
        var replacements = new List<(string From, string To)>();
        string Updated(string relative)
        {
            foreach (var (from, to) in replacements)
            {
                if (relative.StartsWith(from + "/", StringComparison.Ordinal))
                {
                    return to + relative[from.Length..];
                }
            }
            return relative;
        }
        foreach (var folder in next.Folders)
        {
            var target = AssetFolders.RelativePath(next, folder.Id);
            var full = Path.Combine(directory, target);
            AssetDisk.CheckPath(directory, full);
            if (old.Folders.Any(f => f.Id == folder.Id))
            {
                var previous = AssetFolders.RelativePath(old, folder.Id);
                if (Updated(previous) != target)
                {
                    var path = Path.Combine(directory, previous);
                    if (Directory.Exists(path))
                    {
                        Move(path, full);
                    }
                    replacements.Add((previous, target));
                }
            }
            Directory.CreateDirectory(full);
        }

        string? Relocate(string? source, string? target)
        {
            if (string.IsNullOrEmpty(source))
            {
                return target;
            }
            if (!source.StartsWith("Assets/", StringComparison.Ordinal) || source.Contains('\\') ||
                source.Split('/').Any(part => part is "." or ".." or ""))
            {
                throw new InvalidDataException("只允许整理 Assets 目录下的工程文件。");
            }
            var path = Path.Combine(directory, Updated(source));
            AssetDisk.CheckPath(directory, path);
            if (target is null)
            {
                if (File.Exists(path))
                {
                    SystemTrash.Send(path);
                }
                return null;
            }
            if (target == source)
            {
                return Updated(source);
            }
            var full = Path.Combine(directory, target);
            AssetDisk.CheckPath(directory, full);
            if (!Path.GetFullPath(full).StartsWith(Path.Combine(directory, "Assets") + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                throw new InvalidDataException("目标超出素材目录。");
            }
            if (File.Exists(path) && path != full)
            {
                Move(path, full);
            }
            return target;
        }

        foreach (var item in old.Timelines.Where(t => next.Timelines.All(n => n.Id != t.Id)))
        {
            Relocate(item.Path, null);
        }
        foreach (var item in old.Graphs.Where(g => next.Graphs.All(n => n.Id != g.Id)))
        {
            Relocate(item.Path, null);
        }
        foreach (var item in old.Scripts.Where(s => next.Scripts.All(n => n.Id != s.Id)))
        {
            Relocate(item.Path, null);
        }
        foreach (var item in old.Assets.Where(a => next.Assets.All(n => n.Id != a.Id)))
        {
            if (old.Timelines.Any(t => t.Id != old.TimelineId && (t.MasterId == item.Id ||
                t.Tracks.Any(track => track.AssetId == item.Id) || t.Scenes.Any(s => s.ImageId == item.Id) ||
                t.Graph?.Nodes.Any(n => n.AssetId == item.Id) == true)) ||
                old.Graphs.Any(g => g.Graph.Nodes.Any(n => n.AssetId == item.Id)) ||
                old.Graph?.Nodes.Any(n => n.AssetId == item.Id) == true || old.Scenes.Any(s => s.ImageId == item.Id))
            {
                throw new InvalidDataException("仍有时间轴、场景或图引用该素材，请先解除引用。");
            }
            if (!item.Linked && item.Path.StartsWith("Assets/", StringComparison.Ordinal))
            {
                Relocate(item.Path, null);
            }
        }
        return next with
        {
            Timelines = next.Timelines.Select(t => t with
            {
                Path = Relocate(old.Timelines.FirstOrDefault(n => n.Id == t.Id)?.Path, t.Path)!
            }).ToArray(),
            Graphs = next.Graphs.Select(g => g with
            {
                Path = Relocate(old.Graphs.FirstOrDefault(n => n.Id == g.Id)?.Path, g.Path)!
            }).ToArray(),
            Scripts = next.Scripts.Select(s =>
            {
                if (s.Path is null)
                {
                    return s;
                }
                var folder = AssetFolders.RelativePath(next, AssetFolders.FolderOf(next, s));
                var name = old.Scripts.FirstOrDefault(n => n.Id == s.Id)?.Label == s.Label
                    ? Path.GetFileName(s.Path) : s.Label + Path.GetExtension(s.Path);
                return s with { Path = Relocate(s.Path, $"{folder}/{name}") };
            }).ToArray(),
            Assets = next.Assets.Select(a =>
            {
                if (a.Linked || !a.Path.StartsWith("Assets/", StringComparison.Ordinal))
                {
                    return a;
                }
                var folder = AssetFolders.RelativePath(next, AssetFolders.FolderOf(next, a));
                var name = old.Assets.FirstOrDefault(item => item.Id == a.Id)?.Alias == a.Alias
                    ? Path.GetFileName(a.Path) : a.Name;
                if (!Path.GetExtension(name).Equals(Path.GetExtension(a.Path), StringComparison.OrdinalIgnoreCase))
                {
                    name += Path.GetExtension(a.Path);
                }
                return a with
                {
                    Path = Relocate(a.Path, $"{folder}/{name}")!,
                    Alias = name == Path.GetFileName(a.Path) ? a.Alias : null
                };
            }).ToArray()
        };
    }

    private static void Move(string path, string target)
    {
        if (Directory.Exists(path))
        {
            Directory.Move(path, target);
        }
        else
        {
            File.Move(path, target);
        }
    }
}
