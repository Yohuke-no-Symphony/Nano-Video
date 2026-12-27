using System.Diagnostics;

namespace VisualMusic.Desktop.Studio;

internal static class ExternalEditorLauncher
{
    public static void Open(string editor, string project, string? source = null, int line = 1, int column = 1)
    {
        if (!File.Exists(project))
        {
            throw new FileNotFoundException("脚本工程不存在。", project);
        }
        if (source is not null && !File.Exists(source))
        {
            throw new FileNotFoundException("脚本文件不存在。", source);
        }
        using var process = Process.Start(Build(editor, project, source, line, column));
    }

    internal static ProcessStartInfo Build(string editor, string project, string? source, int line, int column)
    {
        if (string.IsNullOrWhiteSpace(editor))
        {
            return new(source ?? project) { UseShellExecute = true };
        }
        var app = OperatingSystem.IsMacOS() && IsBundle(editor);
        if (!Path.IsPathFullyQualified(editor) || (!app && !File.Exists(editor)))
        {
            throw new FileNotFoundException("找不到外部编辑器，请检查偏好设置。", editor);
        }

        var name = Path.GetFileNameWithoutExtension(editor);
        var rider = name.Contains("Rider", StringComparison.OrdinalIgnoreCase);
        var code = name.Equals("code", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Visual Studio Code", StringComparison.OrdinalIgnoreCase) ||
            name.Equals("Cursor", StringComparison.OrdinalIgnoreCase);
        var executable = app ? Path.Combine(editor, "Contents", rider ? "MacOS/rider" : "Resources/app/bin/code") : editor;
        var useOpen = app && (!(rider || code) || !File.Exists(executable));
        ProcessStartInfo info = new(useOpen ? "/usr/bin/open" : executable) { UseShellExecute = false };
        if (useOpen)
        {
            info.ArgumentList.Add("-a");
            info.ArgumentList.Add(editor);
        }
        info.ArgumentList.Add(project);
        if (source is not null)
        {
            line = Math.Max(1, line);
            column = Math.Max(1, column);
            if (!useOpen && code)
            {
                info.ArgumentList.Add("--goto");
                info.ArgumentList.Add($"{source}:{line}:{column}");
            }
            else
            {
                if (!useOpen && rider)
                {
                    info.ArgumentList.Add("--line");
                    info.ArgumentList.Add(line.ToString());
                    info.ArgumentList.Add("--column");
                    info.ArgumentList.Add(column.ToString());
                }
                info.ArgumentList.Add(source);
            }
        }
        return info;
    }

    public static bool IsBundle(string path) => path.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
        && Directory.Exists(path) && File.Exists(Path.Combine(path, "Contents", "Info.plist"));
}
