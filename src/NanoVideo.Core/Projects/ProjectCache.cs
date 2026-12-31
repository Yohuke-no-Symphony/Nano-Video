using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

/// <summary>Resolves rebuildable project data without creating folders or following links outside the project.</summary>
public static class ProjectCache
{
    public const string FOLDER_NAME = "Caches";
    public const string AUDIO = "Audio";
    public const string BEATS = "Beats";
    public const string TIMELINE_AUDIO = "TimelineAudio";
    public const string SPECTRUM = "Spectrum";
    public const string IMPORTS = "Imports";
    public const string IMPORTED = "Imported";
    public const string IDE = "IDE";
    public const string ASSET_DATABASE = "AssetDatabase";
    public const string SCRIPT_ASSEMBLIES = "ScriptAssemblies";
    public const string OBJECTS = "Objects";
    public const string LIB = "Lib";
    public const string BIN = "Bin";
    public const string OBJ = "Obj";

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
