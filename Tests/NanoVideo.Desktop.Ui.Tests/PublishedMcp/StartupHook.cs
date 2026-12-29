using System.Reflection;
using NanoVideo.Desktop.Ui.Tests;

// Loaded by the .NET host only for the dedicated published-app acceptance build.
internal static class StartupHook
{
    public static void Initialize()
    {
        var directory = Environment.GetEnvironmentVariable("NANOVIDEO_MCP_PROBE");
        if (directory is null || Assembly.GetEntryAssembly()?.GetName().Name != "NanoVideo.Desktop" ||
            Environment.GetEnvironmentVariable("NANOVIDEO_PREFERENCES_DIRECTORY") != Path.Combine(directory, "Profile"))
        {
            return;
        }
        Environment.SetEnvironmentVariable("DOTNET_STARTUP_HOOKS", null);
        Environment.SetEnvironmentVariable("NANOVIDEO_MCP_PROBE", null);
        _ = Task.Run(async () =>
        {
            try
            {
                await PublishedMcpUi.RunAsync(directory);
            }
            catch (Exception error)
            {
                await File.WriteAllTextAsync(Path.Combine(directory, "error.txt"), error.ToString());
            }
        });
    }
}
