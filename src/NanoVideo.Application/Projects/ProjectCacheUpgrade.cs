using System.Security.Cryptography;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

// Run only after open confirmation. Older projects can have both a lowercase cache and outputs beside sources.
internal static class ProjectCacheUpgrade
{
    private const string LEGACY = "caches";
    private static readonly (string Previous, string Current)[] folders =
    [
        ("audio", ProjectCache.AUDIO), ("beats", ProjectCache.BEATS),
        ("timeline-audio", ProjectCache.TIMELINE_AUDIO), ("spectrum", ProjectCache.SPECTRUM),
        ("imports", ProjectCache.IMPORTS), ("imported", ProjectCache.IMPORTED), ("ide", ProjectCache.IDE)
    ];

    internal static bool Apply(ProjectFile file)
    {
        var directory = file.DirectoryPath;
        RenameCache(directory);
        var cache = ProjectCache.Resolve(directory);
        var restored = RenameFolders(directory, cache, folders);
        restored |= RenameFolders(directory, ProjectCache.Resolve(directory, ProjectCache.IMPORTED),
            [("objects", ProjectCache.OBJECTS)]);
        RenameFolders(directory, ProjectCache.Resolve(directory, ProjectCache.IDE),
            [("lib", ProjectCache.LIB), ("bin", ProjectCache.BIN), ("obj", ProjectCache.OBJ)]);
        var children = file.Document.Assets.Select(item => (item.Id, item.Path, item.Origin))
            .Concat(file.Document.Resources.Select(item => (item.Id, item.Path, item.Origin)));
        foreach (var (id, relative, origin) in children)
        {
            if (origin is null || !AssetDisk.IsImportOutput(relative) ||
                string.IsNullOrWhiteSpace(origin.Key) || origin.StableId() != id)
            {
                continue;
            }
            var destination = AssetDisk.Resolve(directory, relative);
            var previous = Path.Combine(directory, relative);
            if (File.Exists(destination) || !File.Exists(previous) || Path.Exists(previous + ".meta"))
            {
                continue;
            }
            AssetDisk.CheckPath(directory, previous);
            var name = Path.GetFileNameWithoutExtension(previous);
            var prefix = $".nvimport-{id:N}-";
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || name.Length != prefix.Length + 64)
            {
                continue;
            }
            using (var stream = File.OpenRead(previous))
            {
                if (Convert.ToHexString(SHA256.HashData(stream)) != name[prefix.Length..])
                {
                    continue;
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Move(previous, destination);
            restored = true;
        }
        return restored;
    }

    private static void RenameCache(string directory)
    {
        var source = Path.Combine(directory, LEGACY);
        if (!Directory.Exists(source))
        {
            return;
        }
        // Inspect actual names even on case-insensitive volumes. Never merge two existing directories.
        var names = Directory.EnumerateFileSystemEntries(directory).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        if (!names.Contains(LEGACY) || names.Contains(ProjectCache.FOLDER_NAME))
        {
            return;
        }
        AssetDisk.CheckPath(directory, source);
        if (Directory.EnumerateFileSystemEntries(source).Select(Path.GetFileName).Any(name =>
            name is not (ProjectCache.SCRIPT_ASSEMBLIES or ProjectCache.ASSET_DATABASE or ".DS_Store" or "Thumbs.db") &&
            !folders.Any(pair => pair.Previous == name || pair.Current == name)))
        {
            return;
        }
        Directory.Move(source, ProjectCache.Resolve(directory));
    }

    private static bool RenameFolders(string directory, string parent, (string Previous, string Current)[] changes)
    {
        if (!Directory.Exists(parent))
        {
            return false;
        }
        // Only look at the spelling of directory entries. Directory.Exists can match both spellings.
        var names = Directory.EnumerateFileSystemEntries(parent).Select(Path.GetFileName).ToHashSet(StringComparer.Ordinal);
        var restored = false;
        foreach (var (previous, current) in changes)
        {
            if (!names.Contains(previous) || names.Contains(current))
            {
                continue;
            }
            var from = Path.Combine(parent, previous);
            var to = Path.Combine(parent, current);
            AssetDisk.CheckPath(directory, from);
            AssetDisk.CheckPath(directory, to);
            if (Directory.Exists(from))
            {
                Directory.Move(from, to);
                restored |= current is ProjectCache.IMPORTED or ProjectCache.OBJECTS;
            }
        }
        return restored;
    }
}
