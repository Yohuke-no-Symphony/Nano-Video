using System.Diagnostics;
using NanoVideo.Pipeline;
using System.Globalization;
using System.Text;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Export.Worker;

internal static class Program
{
    internal static async Task<int> Main(string[] args)
    {
        if (args is not ["--export-worker"])
        {
            return 2;
        }
        Console.OutputEncoding = new UTF8Encoding(false);
        using var cancellation = new CancellationTokenSource();
        var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        WorkerProgress? progress = null;
        var modules = Task.CompletedTask;
        try
        {
            var profile = ExportProfile.OpenForWorker();
            modules = Task.Run(() =>
            {
                EngineModules.LoadDefaults();
                if (profile is not null)
                {
                    profile.ModulesLoaded = Stopwatch.GetTimestamp();
                }
            });
            var line = await input.ReadLineAsync().ConfigureAwait(false);
            if (profile is not null)
            {
                profile.RequestRead = Stopwatch.GetTimestamp();
            }
            var request = JsonSerializer.Deserialize<ExportRequest>(line ?? "")
                ?? throw new InvalidDataException(LanguageCatalog.Get("ExportWorkerEmptyRequest"));
            await modules.ConfigureAwait(false);
            progress = new(request.JobId);
            if (request.LanguageId is { } languageId)
            {
                LanguageCatalog.Use(languageId);
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(LanguageCatalog.Current);
                CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture;
            }
            var snapshot = new ProjectFile(request.ProjectPath, request.Restore()).WithSnapshotCache();
            if (profile is not null)
            {
                profile.Restored = Stopwatch.GetTimestamp();
            }
            _ = Task.Run(() => WatchParentAsync(input, cancellation));
            var report = await OfflineRenderer.RunAsync(snapshot, request.TemporaryPath, cancellation.Token,
                progress, request.Trusted, request.FrameIndex, request.Settings,
                request.FrameIndex.HasValue ? null : profile).ConfigureAwait(false);
            cancellation.Token.ThrowIfCancellationRequested();
            progress.Complete(new FileInfo(request.TemporaryPath).Length, report);
            return 0;
        }
        catch (Exception error)
        {
            await modules.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            Console.Error.WriteLine(error);
            progress?.Fail(error.Message);
            return 1;
        }
    }

    private static async Task WatchParentAsync(StreamReader input, CancellationTokenSource cancellation)
    {
        try
        {
            await input.ReadLineAsync().ConfigureAwait(false);
        }
        catch (IOException)
        {
        }
        finally
        {
            await cancellation.CancelAsync().ConfigureAwait(false);
        }
    }
}
