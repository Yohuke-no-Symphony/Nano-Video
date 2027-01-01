using NanoVideo.Pipeline;
using Avalonia;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop;

internal static class Program
{
    internal static long EntryTime { get; private set; }

    [STAThread]
    internal static int Main(string[] args)
    {
        EntryTime = System.Diagnostics.Stopwatch.GetTimestamp();
        EngineModules.LoadDefaults();
        if (args is ["--script-project", ..])
        {
            if (args.Length != 2)
            {
                Console.Error.WriteLine(UiLanguage.Format("Usage", "--script-project"));
                return 2;
            }
            try
            {
                Console.WriteLine(ScriptWorkspace.Export(ProjectOpenPlan.Read(args[1]).Complete(refresh: false)));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
        if (args is ["--measure-preview", ..] &&
            (args is not [_, _] and not [_, _, "--simplified"] || args[1].StartsWith("--", StringComparison.Ordinal)))
        {
            Console.Error.WriteLine(UiLanguage.Format("Usage", "--measure-preview") + " [--simplified]");
            return 2;
        }
        if (args is ["--export", ..])
        {
            if (args is not [_, var path, var output, ..] || path.StartsWith("--", StringComparison.Ordinal) ||
                output.StartsWith("--", StringComparison.Ordinal) || !ExportOptions(args.AsSpan(3), out var trusted, out var version))
            {
                Console.Error.WriteLine(UiLanguage.Get("VersionExportUsage"));
                return 2;
            }
            using var cancel = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) =>
            {
                e.Cancel = true;
                cancel.Cancel();
            };
            try
            {
                var timer = System.Diagnostics.Stopwatch.StartNew();
                var progress = new ExportProgress(timer);
                var file = ProjectOpenPlan.Read(path, cancel.Token, null).Complete(refresh: false);
                VideoExport.RunAsync(file, output, cancel.Token, progress, trusted: trusted, versionId: version,
                        diagnostic: value => Console.Error.WriteLine(
                            $"{value.Kind}  {value.Source}  {value.Backend}  {value.Message}".TrimEnd()))
                    .GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
        var app = AppBuilder.Configure<App>().UsePlatformDetect();
        // Some remote displays throttle composition swap chains. Keep this process-local
        // and opt-in, leaving Avalonia's GPU and software fallback order intact.
        if (OperatingSystem.IsWindows() && string.Equals(Environment.GetEnvironmentVariable("NANOVIDEO_WIN32_COMPOSITION"),
            nameof(Win32CompositionMode.RedirectionSurface), StringComparison.OrdinalIgnoreCase))
        {
            app.With(new Win32PlatformOptions { CompositionMode = [Win32CompositionMode.RedirectionSurface] });
        }
        return app.LogToTrace().StartWithClassicDesktopLifetime(args);
    }

    private static bool ExportOptions(ReadOnlySpan<string> options, out bool trusted, out string? version)
    {
        trusted = false;
        version = null;
        while (!options.IsEmpty)
        {
            if (options[0] == "--trust-code" && !trusted)
            {
                trusted = true;
                options = options[1..];
            }
            else if (options is ["--version", var id, ..] && version is null &&
                !string.IsNullOrWhiteSpace(id) && !id.StartsWith("--", StringComparison.Ordinal))
            {
                version = id;
                options = options[2..];
            }
            else
            {
                return false;
            }
        }
        return true;
    }
}
