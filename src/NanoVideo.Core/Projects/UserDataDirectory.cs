namespace NanoVideo.Core.Projects;

/// <summary>Local data directory shared by the desktop, worker and script compilation cache. Explicit overrides require absolute paths.</summary>
public static class UserDataDirectory
{
    public const string VARIABLE = "NANOVIDEO_PREFERENCES_DIRECTORY";

    public static string Current => Resolve(Environment.GetEnvironmentVariable(VARIABLE),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    public static string Resolve(string? directory, string defaultHome)
    {
        if (string.IsNullOrEmpty(directory))
        {
            return Path.Combine(defaultHome, "NanoVideo");
        }
        if (!Path.IsPathFullyQualified(directory))
        {
            throw new ArgumentException(VARIABLE, nameof(directory));
        }
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
    }
}
