using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Workbench;

internal sealed record EditorChoice(string Label, string? Path)
{
    public override string ToString() => Label;

    public static EditorChoice[] Discover()
    {
        List<EditorChoice> choices = [new(UiLanguage.Get("Settings.Auto"), "auto"), new(UiLanguage.Get("DefaultApp"), "")];
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        List<string> paths = [];
        if (OperatingSystem.IsMacOS())
        {
            foreach (var folder in new[] { "/Applications", System.IO.Path.Combine(home, "Applications") })
            {
                if (Directory.Exists(folder))
                {
                    var options = new EnumerationOptions { IgnoreInaccessible = true };
                    foreach (var sub in Directory.EnumerateDirectories(folder, "*", options).Where(p => !p.EndsWith(".app")))
                    {
                        paths.Add(System.IO.Path.Combine(sub, "Rider.app"));
                    }
                }
                foreach (var editor in new[] { "Rider", "JetBrains Rider", "Visual Studio Code", "Cursor", "Sublime Text" })
                {
                    paths.Add(System.IO.Path.Combine(folder, editor + ".app"));
                }
            }
        }
        else
        {
            var extension = OperatingSystem.IsWindows() ? ".exe" : "";
            foreach (var folder in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(System.IO.Path.PathSeparator))
            {
                if (System.IO.Path.IsPathFullyQualified(folder))
                {
                    foreach (var editor in new[] { "rider", "rider64", "code", "cursor", "devenv" })
                    {
                        paths.Add(System.IO.Path.Combine(folder, editor + extension));
                    }
                }
            }
            if (OperatingSystem.IsWindows())
            {
                foreach (var root in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                    System.IO.Path.Combine(home, "AppData", "Local", "Programs") })
                {
                    paths.Add(System.IO.Path.Combine(root, "Microsoft VS Code", "Code.exe"));
                    paths.Add(System.IO.Path.Combine(root, "cursor", "Cursor.exe"));
                    var vs = System.IO.Path.Combine(root, "Microsoft Visual Studio");
                    if (Directory.Exists(vs))
                    {
                        var directories = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 4 };
                        paths.AddRange(Directory.EnumerateFiles(vs, "devenv.exe", directories));
                    }
                    var jetBrains = System.IO.Path.Combine(root, "JetBrains");
                    if (Directory.Exists(jetBrains))
                    {
                        var options = new EnumerationOptions { IgnoreInaccessible = true };
                        foreach (var version in Directory.EnumerateDirectories(jetBrains, "*Rider*", options))
                        {
                            paths.Add(System.IO.Path.Combine(version, "bin", "rider64.exe"));
                        }
                    }
                }
            }
        }
        var toolbox = OperatingSystem.IsMacOS()
            ? System.IO.Path.Combine(home, "Library/Application Support/JetBrains/Toolbox/apps")
            : System.IO.Path.Combine(home, "AppData/Local/JetBrains/Toolbox/apps");
        if (Directory.Exists(toolbox))
        {
            var options = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = true, MaxRecursionDepth = 4 };
            paths.AddRange(Directory.EnumerateFileSystemEntries(toolbox, OperatingSystem.IsMacOS() ? "Rider.app" : "rider64.exe", options));
        }
        choices.AddRange(paths.Where(p => File.Exists(p) || ExternalEditorLauncher.IsBundle(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(p => System.IO.Path.GetFileName(p).Contains("Rider", StringComparison.OrdinalIgnoreCase))
            .Select(p => new EditorChoice(System.IO.Path.GetFileNameWithoutExtension(p), p)));
        choices.Add(new(UiLanguage.Get("Custom"), null));
        return [.. choices];
    }
}
