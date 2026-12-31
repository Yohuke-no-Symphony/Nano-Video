using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

/// <summary>Resolves rebuildable project data without creating folders or following links outside the project.</summary>
public static class ProjectCache
{
    public const string FOLDER_NAME = "Caches";

    public static string Resolve(string projectDirectory, params string[] parts)
    {
        var path = Path.GetFullPath(Path.Combine(projectDirectory, FOLDER_NAME));
        CheckLink(path);
        foreach (var part in parts)
        {
            if (string.IsNullOrEmpty(part) || part is "." or ".." || part.Contains('/') || part.Contains('\\') ||
                part.Contains(':') || part.EndsWith(' ') || part.EndsWith('.'))
            {
                throw new InvalidDataException(LanguageCatalog.Format("ProjectInvalidFileLocation", part));
            }
            path = Path.Combine(path, part);
            CheckLink(path);
        }
        return path;
    }

    private static void CheckLink(string path)
    {
        if (new FileInfo(path).LinkTarget is not null)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectPathSymlink"));
        }
    }
}
