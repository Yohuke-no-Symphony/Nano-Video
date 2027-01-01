using Avalonia;
using Avalonia.Threading;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class InspectorProfileProbe
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length is not 1 and not 2 || args.Length == 2 && args[1] != "--quick")
        {
            Console.Error.WriteLine("InspectorProfileProbe <directory> [--quick]");
            return 2;
        }
        var output = Directory.CreateDirectory(args[0]).FullName;
        var root = Directory.CreateTempSubdirectory("nv-inspector-benchmark-");
        using var quit = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(7));
        try
        {
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var file = PlaybackProbe.PrepareInspectorFixture(root.FullName);
            var local = root.CreateSubdirectory("Preferences").FullName;
            var trust = new ScriptTrust();
            trust.Open(local, file.Path);
            trust.Grant(true);
            var host = new StudioHost(local);
            host.Configure(host.Settings with { AutoRefreshAssets = false });
            var window = App.CreateMainWindow();
            window.Width = 1580;
            window.Height = 960;
            var studio = new StudioController(window, host);
            var result = 1;
            window.Opened += async (_, _) =>
            {
                try
                {
                    window.ShowPanel(WorkbenchPanel.Preview);
                    await Task.Delay(350, timeout.Token);
                    await PlaybackProbe.ProfileInspectorsAsync(studio, file, output, args.Length == 2, timeout.Token);
                    result = 0;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                }
                finally
                {
                    window.Close();
                    try
                    {
                        await host.Tasks.DrainAsync(quit.Token);
                    }
                    catch (Exception error)
                    {
                        Console.Error.WriteLine(error);
                        result = 1;
                    }
                    finally
                    {
                        quit.Cancel();
                    }
                }
            };
            window.Show();
            Dispatcher.UIThread.MainLoop(quit.Token);
            if (window.IsVisible)
            {
                window.Close();
            }
            return result;
        }
        finally
        {
            root.Delete(true);
        }
    }
}
