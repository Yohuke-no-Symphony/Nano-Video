namespace NanoVideo.Core.Projects;

/// <summary>桌面、工作进程和脚本编译缓存共用的本机数据目录。独立配置须使用绝对路径。</summary>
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
