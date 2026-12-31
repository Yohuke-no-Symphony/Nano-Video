using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class AssetDisk
{
    public static void CheckPath(string directory, string fullPath)
    {
        var relative = Path.GetRelativePath(directory, fullPath);
        if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectPathOutsideFolder"));
        }
        foreach (var component in relative.Split(Path.DirectorySeparatorChar))
        {
            directory = Path.Combine(directory, component);
            if (new FileInfo(directory).LinkTarget is not null)
            {
                throw new InvalidDataException(LanguageCatalog.Get("ProjectPathSymlink"));
            }
        }
    }

    public static bool IsImportOutput(string relative) =>
        relative.StartsWith("Assets/.nvimport-", StringComparison.OrdinalIgnoreCase);

    public static string Resolve(string directory, string relative)
    {
        if (!relative.StartsWith("Assets/", StringComparison.Ordinal) || relative.Contains('\\') ||
            relative.Split('/').Any(part => part is "" or "." or ".." || part.Contains(':')) ||
            relative.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(LanguageCatalog.Format("ProjectInvalidFileLocation", relative));
        }
        // The manifest and packages keep stable logical names. Only this reserved flat namespace maps to cache objects.
        if (IsImportOutput(relative))
        {
            if (relative.AsSpan("Assets/".Length).Contains('/'))
            {
                throw new InvalidDataException(LanguageCatalog.Format("ProjectInvalidFileLocation", relative));
            }
            var name = Path.GetFileName(relative);
            var output = ProjectCache.Resolve(directory, ProjectCache.IMPORTED, ProjectCache.OBJECTS, name);
            // Read-only snapshots and the initial open check can precede cache directory migration.
            if (!File.Exists(output))
            {
                var legacy = ProjectCache.Resolve(directory, "imported", "objects", name);
                if (File.Exists(legacy))
                {
                    return legacy;
                }
            }
            return output;
        }
        var path = Path.GetFullPath(relative, directory);
        CheckPath(directory, path);
        return path;
    }

    public static string AvailablePath(string directory, string folder, string name, bool isFolder = false,
        Func<string, bool>? reserve = null)
    {
        if (IsImportOutput($"{folder}/{name}"))
        {
            throw AssetMetadata.Invalid(name);
        }
        return AvailablePath(directory, folder, name, isFolder, reserve, null);
    }

    internal static string AvailablePath(string directory, string folder, string name, bool isFolder,
        Func<string, bool>? reserve, Dictionary<string, HashSet<string>>? listing)
    {
        var parent = Path.GetDirectoryName(Resolve(directory, $"{folder}/{name}"))!;
        if (listing == null || !listing.TryGetValue(parent, out var occupied))
        {
            occupied = new(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(parent))
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(parent))
                {
                    occupied.Add(Path.GetFileName(entry).Normalize());
                }
            }
            listing?.Add(parent, occupied);
        }
        var stem = isFolder ? name : Path.GetFileNameWithoutExtension(name);
        var extension = isFolder ? "" : Path.GetExtension(name);
        for (var i = 1; ; i++)
        {
            var candidate = i == 1 ? name : $"{stem} {i}{extension}";
            var key = candidate.Normalize();
            var relative = $"{folder}/{candidate}";
            if (!occupied.Contains(key) && !occupied.Contains(key + ".meta") && (reserve is null || reserve(relative)))
            {
                return relative;
            }
        }
    }

    public static ProjectFile Materialize(ProjectFile file) => Materialize(file, null);

    internal static ProjectFile Materialize(ProjectFile file, ProjectWritePlan? plan)
    {
        var document = file.Document;
        foreach (var folder in AssetFolders.All(document))
        {
            var path = Path.Combine(file.DirectoryPath, AssetFolders.RelativePath(document, folder.Id));
            CheckPath(file.DirectoryPath, path);
            if (plan is null)
            {
                Directory.CreateDirectory(path);
            }
            else
            {
                plan.MakeDirectory(path);
            }
        }
        var assets = document.Assets.Select(asset =>
        {
            var source = AssetCatalog.Resolve(file, asset);
            if (asset.Origin is not null)
            {
                var binary = plan?.StagedBinary(source) ?? source;
                return File.Exists(binary) ? asset with { Fingerprint = Stamp(binary) } : asset;
            }
            var folder = AssetFolders.RelativePath(document, AssetFolders.FolderOf(document, asset));
            var target = Path.Combine(file.DirectoryPath, folder, Path.GetFileName(source));
            CheckPath(file.DirectoryPath, target);
            if (plan?.StagedBinary(source) is { } staged)
            {
                return asset with { Fingerprint = Stamp(staged) };
            }
            if (!File.Exists(source))
            {
                return asset;
            }
            if (source != target)
            {
                CheckPath(file.DirectoryPath, source);
                for (var i = 2; Exists(target) || Exists(target + ".meta"); i++)
                {
                    target = Path.Combine(file.DirectoryPath, folder,
                        $"{Path.GetFileNameWithoutExtension(source)} {i}{Path.GetExtension(source)}");
                }
                AssetMetadata.Check(file.DirectoryPath, source, asset.Id, "Media");
                Move(source, target);
                if (File.Exists(source + ".meta"))
                {
                    Move(source + ".meta", target + ".meta");
                }
            }
            return asset with { Path = Relative(file, target), Fingerprint = Stamp(plan is null ? target : source) };
        }).ToArray();
        return file with { Document = document with { Assets = assets } };

        bool Exists(string path) => plan?.Exists(path) ?? Path.Exists(path);

        void Move(string from, string to)
        {
            if (plan is null)
            {
                File.Move(from, to);
            }
            else
            {
                plan.Relocate(from, to);
            }
        }
    }

    public static Guid Folder(ProjectDocument document, string path)
    {
        var folder = Path.GetDirectoryName(path)?.Replace('\\', '/');
        return document.Folders.FirstOrDefault(f => AssetFolders.RelativePath(document, f.Id) == folder)?.Id ?? AssetFolders.Root;
    }

    public static Guid Folder(ProjectDocument document, string path, Guid root) => Folder(document, path);

    public static ProjectFile Refresh(ProjectFile file, bool reloadDocuments = true) =>
        AssetDatabase.Refresh(file, reloadDocuments);

    public static string Stamp(string path)
    {
        var entry = new FileInfo(path);
        return $"{entry.Length}/{entry.LastWriteTimeUtc.Ticks}";
    }

    internal static string Relative(ProjectFile file, string path) =>
        Path.GetRelativePath(file.DirectoryPath, path).Replace('\\', '/');
}
