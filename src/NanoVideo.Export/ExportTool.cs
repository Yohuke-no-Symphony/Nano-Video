using System.Diagnostics;
using NanoVideo.Localization;

namespace NanoVideo.Export;

internal static class ExportTool
{
    internal static async Task<string?> RunAsync(string executable, IEnumerable<string> arguments,
        CancellationToken token, bool allowFailure = false)
    {
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start)
            ?? throw new IOException(LanguageCatalog.Format("MediaToolStartFailed", executable));
        using var stop = token.Register(() => Stop(process));
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode == 0)
        {
            return await stdout.ConfigureAwait(false);
        }
        if (allowFailure)
        {
            return null;
        }
        var message = (await stderr.ConfigureAwait(false)).Trim();
        throw new InvalidDataException(LanguageCatalog.Format(
            "MediaToolExitFailed", Path.GetFileName(executable), process.ExitCode, message));
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
        }
    }
}
