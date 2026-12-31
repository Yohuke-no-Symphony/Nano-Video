using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Chooses ordinary project folders for authored motions and masks.</summary>
public static class RigAssetPaths
{
    public static string Folder(ProjectResource owner, string extension) =>
        Folder(owner, extension, HasHan(owner.Path));

    public static string Unique(ProjectDocument document, ProjectResource owner, string fileName, string? projectRoot = null)
    {
        var reserved = document.Resources.Select(r => r.Path.Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Unique(document, owner, fileName, projectRoot, reserved);
    }

    internal static string Unique(ProjectDocument document, ProjectResource owner, string fileName, string? projectRoot,
        HashSet<string> reserved)
    {
        if (string.IsNullOrWhiteSpace(fileName) || fileName.IndexOfAny(['/', '\\', ':']) >= 0 || fileName.Any(char.IsControl))
        {
            throw AssetMetadata.Invalid(fileName);
        }
        var extension = Path.GetExtension(fileName).ToLowerInvariant();
        var chinese = HasHan(owner.Path) || HasHan(document.Name);
        var folder = Folder(owner, extension, chinese);
        var alternate = Folder(owner, extension, !chinese);
        var existing = document.Folders.Where(f => f.Name.Equals(Path.GetFileName(folder), StringComparison.OrdinalIgnoreCase) ||
            f.Name.Equals(Path.GetFileName(alternate), StringComparison.OrdinalIgnoreCase))
            .Select(f => AssetFolders.RelativePath(document, f.Id))
            .ToDictionary(f => f.Normalize(), StringComparer.OrdinalIgnoreCase);
        if ((Find(folder) ?? Find(alternate)) is { } previous)
        {
            folder = previous;
        }
        if (projectRoot is not null)
        {
            return AssetDisk.AvailablePath(projectRoot, folder, fileName, reserve: candidate => reserved.Add(candidate.Normalize()));
        }
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var path = $"{folder}/{fileName}";
        for (var i = 2; !reserved.Add(path.Normalize()); i++)
        {
            path = $"{folder}/{stem} {i}{extension}";
        }
        return path;

        string? Find(string path) => existing.GetValueOrDefault(path.Normalize()) ??
            (projectRoot is not null && Directory.Exists(AssetDisk.Resolve(projectRoot, path)) ? path : null);
    }

    private static string Folder(ProjectResource owner, string extension, bool chinese)
    {
        var name = Path.GetFileNameWithoutExtension(owner.Path);
        if (owner.Extension != ".nvrig" || owner.Origin is not null || string.IsNullOrWhiteSpace(name) || name is "." or "..")
        {
            throw AssetMetadata.Invalid(owner.Path);
        }
        var path = Path.GetDirectoryName(owner.Path)!.Replace('\\', '/');
        if (path == "Assets" || !Path.GetFileName(path).Normalize().Equals(name.Normalize(), StringComparison.OrdinalIgnoreCase))
        {
            path += "/" + name;
        }
        var category = extension switch
        {
            ".nvanim" => chinese ? "动作" : "Actions",
            ".nvasset" => chinese ? "遮罩" : "Masks",
            _ => throw AssetMetadata.Invalid(extension)
        };
        return $"{path}/{category}";
    }

    private static bool HasHan(string text) => text.Any(c => c is >= '\u3400' and <= '\u9fff');
}
