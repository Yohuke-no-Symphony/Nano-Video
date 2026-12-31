using System.Security.Cryptography;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

// Run only after open confirmation. Older projects can have both a lowercase cache and outputs beside sources.
internal static class ProjectCacheUpgrade
{
    private const string LEGACY = "caches";

    internal static bool Apply(ProjectFile file)
    {
        var directory = file.DirectoryPath;
        RenameCache(directory);
        var restored = false;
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
        if (Directory.EnumerateFileSystemEntries(source).Any(path => Path.GetFileName(path) is not
            ("audio" or "timeline-audio" or "spectrum" or "beats" or "imports" or "imported" or "ide" or
            "ScriptAssemblies" or ".DS_Store" or "Thumbs.db")))
        {
            return;
        }
        Directory.Move(source, ProjectCache.Resolve(directory));
    }
}
