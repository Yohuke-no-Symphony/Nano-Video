using Avalonia;
using VisualMusic.Application.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Desktop.ScriptProjects;

namespace VisualMusic.Desktop;

internal static class Program
{
    internal static long EntryTime { get; private set; }

    [STAThread]
    internal static int Main(string[] args)
    {
        EntryTime = System.Diagnostics.Stopwatch.GetTimestamp();
        if (args is ["--script-project", ..])
        {
            if (args.Length != 2)
            {
                Console.Error.WriteLine("用法  VisualMusic.Desktop --script-project <path.vmusic>");
                return 2;
            }
            try
            {
                Console.WriteLine(ScriptWorkspace.Export(ProjectStore.Open(args[1])));
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
        if (args is ["--measure-preview", ..] && args.Length != 2)
        {
            Console.Error.WriteLine("用法  VisualMusic.Desktop --measure-preview <path.vmusic>");
            return 2;
        }
        if (args is ["--export", var path, var output, ..] &&
            (args.Length == 3 || args is [_, _, _, "--trust-code"]))
        {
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
                VideoExport.RunAsync(ProjectStore.Open(path), output, cancel.Token, progress, trusted: args.Length == 4)
                    .GetAwaiter().GetResult();
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                return 1;
            }
        }
        return AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace()
            .StartWithClassicDesktopLifetime(args);
    }
}
