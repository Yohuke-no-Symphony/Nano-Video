using System.Diagnostics;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal static class ExternalEditorLauncher
{
    public static void Open(string editor, string project, string? source = null, int line = 1, int column = 1, string? arguments = null)
    {
        if (!File.Exists(project))
        {
            throw new FileNotFoundException(UiLanguage.Get("MissingProject"), project);
        }
        if (source is not null && !File.Exists(source))
        {
            throw new FileNotFoundException(UiLanguage.Get("MissingSource"), source);
        }
        using var process = Process.Start(Build(editor, project, source, line, column, arguments));
    }

    internal static ProcessStartInfo Build(string editor, string project, string? source, int line, int column, string? arguments = null)
    {
        if (editor == "auto")
        {
            editor = EditorChoice.Discover().Select(choice => choice.Path).FirstOrDefault(p => p is not null && Path.IsPathFullyQualified(p)) ?? "";
        }
        if (string.IsNullOrWhiteSpace(editor))
        {
            return new(source ?? project) { UseShellExecute = true };
        }
        var app = OperatingSystem.IsMacOS() && IsBundle(editor);
        if (!Path.IsPathFullyQualified(editor) || (!app && !File.Exists(editor)))
        {
            throw new FileNotFoundException(UiLanguage.Get("MissingIde"), editor);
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
        if (!string.IsNullOrWhiteSpace(arguments))
        {
            if (useOpen)
            {
                info.ArgumentList.Add("--args");
            }
            foreach (var argument in Expand(arguments, project, source, line, column))
            {
                info.ArgumentList.Add(argument);
            }
            return info;
        }
        info.ArgumentList.Add(code ? Path.GetDirectoryName(project)! : project);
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

    internal static string[] Expand(string arguments, string project, string? source, int line, int column)
    {
        // Split the template first. A path supplied by the project must always remain one argument.
        var result = new List<string>();
        var part = new System.Text.StringBuilder();
        var quoted = false;
        var started = false;
        foreach (var character in arguments)
        {
            if (!quoted && char.IsWhiteSpace(character))
            {
                Finish();
                continue;
            }
            started = true;
            if (character == '"')
            {
                quoted = !quoted;
            }
            else
            {
                part.Append(character);
            }
        }
        if (quoted)
        {
            throw new InvalidDataException(UiLanguage.Get("Settings.InvalidArguments"));
        }
        Finish();
        return result.ToArray();

        void Finish()
        {
            if (!started)
            {
                return;
            }
            result.Add(System.Text.RegularExpressions.Regex.Replace(part.ToString(), @"\{(project|directory|file|line|column)\}",
                match => match.Value switch
                {
                    "{project}" => project,
                    "{directory}" => Path.GetDirectoryName(project) ?? "",
                    "{file}" => source ?? project,
                    "{line}" => Math.Max(1, line).ToString(),
                    _ => Math.Max(1, column).ToString()
                }));
            started = false;
            part.Clear();
        }
    }

    internal static ProcessStartInfo Media(string application, string path)
    {
        if (string.IsNullOrWhiteSpace(application))
        {
            return new(path) { UseShellExecute = true };
        }
        if (OperatingSystem.IsMacOS() && IsBundle(application))
        {
            return new("/usr/bin/open") { ArgumentList = { "-a", application, path } };
        }
        if (!Path.IsPathFullyQualified(application) || !File.Exists(application))
        {
            throw new FileNotFoundException(UiLanguage.Format("Settings.MissingApp", application), application);
        }
        return new(application) { ArgumentList = { path } };
    }

    public static bool IsBundle(string path) => path.EndsWith(".app", StringComparison.OrdinalIgnoreCase)
        && Directory.Exists(path) && File.Exists(Path.Combine(path, "Contents", "Info.plist"));
}
