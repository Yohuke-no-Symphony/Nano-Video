using System.Diagnostics;

namespace NanoVideo.Media;

public static class MediaTools
{
    internal static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
        }
    }

    public static string Resolve(string toolName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(toolName);
        var name = Path.GetFileNameWithoutExtension(toolName);
        if (name is not ("ffmpeg" or "ffprobe"))
        {
            throw new ArgumentOutOfRangeException(nameof(toolName));
        }
        var variable = $"NANOVIDEO_{name.ToUpperInvariant()}";
        if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } configured)
        {
            return File.Exists(configured) ? Path.GetFullPath(configured)
                : throw new FileNotFoundException($"{variable} 指定的程序不存在。", configured);
        }

        var executable = OperatingSystem.IsWindows() ? name + ".exe" : name;
        var directories = new[] { AppContext.BaseDirectory, Path.Combine(AppContext.BaseDirectory, "tools") };
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in directories.Concat(path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)))
        {
            var candidate = Path.Combine(directory.Trim('"'), executable);
            if (File.Exists(candidate))
            {
                return Path.GetFullPath(candidate);
            }
        }
        throw new FileNotFoundException($"找不到 {executable}，请将它放入应用的 tools 目录，或配置 {variable}。");
    }
}
