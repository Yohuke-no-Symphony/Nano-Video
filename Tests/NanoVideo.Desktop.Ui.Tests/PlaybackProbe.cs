using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private const int FPS = 60;
    private const int SEEK_COUNT = 37;

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is not (["--quality-check"] or ["--quality-menu", _]) &&
            args.Any(arg => arg is not ("--quick" or "--export" or "--half" or "--quarter" or "--full" or "--auto")))
        {
            Console.Error.WriteLine("PlaybackProbe [--quick] [--export] [--full|--half|--quarter|--auto] | --quality-check | --quality-menu <directory>");
            return 2;
        }
        var root = Directory.CreateTempSubdirectory("nv-playback-");
        using var quit = new CancellationTokenSource(TimeSpan.FromMinutes(18));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(17));
        try
        {
            if (args is ["--quality-check"])
            {
                return VerifyQualityAsync(root.FullName, timeout.Token).GetAwaiter().GetResult();
            }
            AppBuilder.Configure<App>().UsePlatformDetect().SetupWithoutStarting();
            var project = Prepare(root.FullName);
            var local = Directory.CreateDirectory(Path.Combine(root.FullName, "local")).FullName;
            // 只在临时配置目录信任探针刚刚生成的固定脚本，不接收任意工程路径。
            var trust = new ScriptTrust();
            trust.Open(local, project.Path);
            trust.Grant(true);
            var host = new StudioHost(local);
            var window = App.CreateMainWindow();
            window.Width = 1512;
            window.Height = 920;
            var studio = new StudioController(window, host);
            var result = 1;
            window.Opened += async (_, _) =>
            {
                try
                {
                    await Task.Delay(350, timeout.Token);
                    if (args is ["--quality-menu", var directory])
                    {
                        await VerifyMenuAsync(window, studio, host, directory, timeout.Token);
                    }
                    else
                    {
                        PreviewQuality? quality = args.Contains("--quarter") ? PreviewQuality.Quarter :
                            args.Contains("--half") ? PreviewQuality.Half : args.Contains("--auto") ? PreviewQuality.Auto :
                            args.Contains("--full") ? PreviewQuality.Full : null;
                        await MeasureAsync(window, studio, project.Path, args.Contains("--quick"), args.Contains("--export"),
                            quality, timeout.Token);
                    }
                    result = 0;
                }
                catch (Exception error)
                {
                    Console.Error.WriteLine(error);
                }
                finally
                {
                    window.Close();
                    quit.Cancel();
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

    private static async Task MeasureAsync(MainWindow window, StudioController studio, string path, bool quick,
        bool export, PreviewQuality? selected, CancellationToken token)
    {
        var panel = window.GetVisualDescendants().OfType<PreviewPanel>().Single();
        var transport = (PlaybackViewModel)panel.DataContext!;
        if (selected is { } level)
        {
            transport.SelectQuality(level);
        }
        var quality = transport.Quality;
        if (quality != (selected ?? PreviewQuality.Full))
        {
            throw new InvalidOperationException($"Unexpected preview quality {quality}.");
        }
        var frames = new List<PreviewSample>();
        var readback = new List<double>();
        var target = -1L;
        string? backend = null;
        var inspect = false;
        TaskCompletionSource<PreviewSample>? completion = null;
        studio.PreviewRequested += sample =>
        {
            frames.Add(sample);
            if (sample.Index == target && sample.Render.Divisor == 1 && completion is { } next)
            {
                if (inspect)
                {
                    sample.Inspect = (context, render) => readback.Add(Readback(context, render));
                }
                sample.Presented = name =>
                {
                    backend = name;
                    next.TrySetResult(sample);
                };
            }
        };
        async Task<PreviewSample> WaitForFrame(long index, Action request)
        {
            target = index;
            completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
            request();
            try
            {
                return await completion.Task.WaitAsync(TimeSpan.FromSeconds(30), token);
            }
            catch (TimeoutException error)
            {
                throw new InvalidOperationException($"frame {index}, {transport.Status}, {transport.EmptyPreview}", error);
            }
            finally
            {
                completion = null;
            }
        }

        var playSeconds = quick ? 3 : 30;
        var count = quick ? 5 : SEEK_COUNT;
        foreach (var phase in new[] { "cold", "warm" })
        {
            using var memory = new PreviewBenchmarkMemory();
            var start = Stopwatch.GetTimestamp();
            var file = ProjectStore.Open(path);
            var opened = Stopwatch.GetTimestamp();
            var first = await WaitForFrame(0, () => studio.Attach(file));
            var firstFrameMs = Milliseconds(start, first.Completed);
            var seeks = new List<double>();
            for (var i = 0; i < count; i++)
            {
                var frame = 1L + ((i * 17) % SEEK_COUNT) * 50;
                var released = 0L;
                var sample = await WaitForFrame(frame, () =>
                {
                    transport.BeginScrub();
                    transport.Seek((frame + 11.25) / FPS);
                    transport.Seek((frame + .25) / FPS);
                    released = Stopwatch.GetTimestamp();
                    transport.EndScrub();
                });
                seeks.Add(Milliseconds(released, sample.Completed));
            }
            readback.Clear();
            inspect = true;
            for (var i = 0; i < 5; i++)
            {
                var frame = 45L + 90 * i;
                await WaitForFrame(frame, () => transport.Seek((frame + .25) / FPS));
            }
            inspect = false;
            await WaitForFrame(0, () => transport.Seek(0));
            frames.Clear();
            var playing = Stopwatch.GetTimestamp();
            transport.Toggle();
            while (transport.Position < 1 + playSeconds + .15)
            {
                if (!transport.Playing || Stopwatch.GetElapsedTime(playing).TotalSeconds > playSeconds + 15)
                {
                    throw new InvalidOperationException($"Playback stopped at {transport.Position:F3}. {transport.Status}");
                }
                await Task.Delay(35, token);
            }
            transport.Toggle();
            await Task.Delay(150, token);
            var measured = frames.Where(frame => frame.Index >= FPS && frame.Index < FPS * (1 + playSeconds)).ToArray();
            var rendered = measured.Where(frame => frame.Completed > 0).DistinctBy(frame => frame.Index).ToArray();
            var offsets = rendered.Select(frame => (frame.AudioSeconds - frame.Index / (double)FPS) * 1000).ToArray();
            var peak = memory.Report();
            var exportMs = (double?)null;
            if (export)
            {
                var output = Path.Combine(Path.GetDirectoryName(path)!, phase + ".mp4");
                var begin = Stopwatch.GetTimestamp();
                await VideoExport.RunAsync(file, output, token, trusted: true);
                exportMs = Milliseconds(begin, Stopwatch.GetTimestamp());
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                phase,
                os = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                processors = Environment.ProcessorCount,
                backend,
                shaderBackend = rendered.FirstOrDefault()?.Render.Backend?.ToString(),
                canvas = "1920x1080",
                windowDpiScale = window.RenderScaling,
                quality = quality.ToString(),
                previewScale = rendered.GroupBy(frame => 1d / frame.Render.Divisor)
                    .ToDictionary(group => group.Key, group => group.Count()),
                proxyHits = rendered.Sum(frame => frame.Render.ProxyHits),
                proxyMisses = rendered.Sum(frame => frame.Render.ProxyMisses),
                pausedScale = 1d / transport.PreviewDivisor,
                projectOpenMs = Milliseconds(start, opened),
                firstFrameMs,
                scrubReleaseMs = Distribution(seeks),
                playback = new
                {
                    startSeconds = 1,
                    playSeconds,
                    expected = FPS * playSeconds,
                    requested = measured.Length,
                    submitted = measured.Count(frame => frame.Submitted > 0),
                    drawn = rendered.Length,
                    early = offsets.Count(offset => offset < 0),
                    late = offsets.Count(offset => offset >= 1000d / FPS),
                    onTime = offsets.Count(offset => offset >= 0 && offset < 1000d / FPS),
                    audioMinusFrameMs = Distribution(offsets),
                    scriptRoundTripMs = Distribution(rendered.Select(frame => frame.Render.Script.TotalMilliseconds)),
                    shaderUploadRenderCopyMs = Distribution(rendered.Select(frame => frame.ShaderTime.TotalMilliseconds)),
                    requestToDrawMs = Distribution(rendered.Select(frame => Milliseconds(frame.Requested, frame.Completed))),
                    submitToDrawMs = Distribution(rendered.Select(frame => Milliseconds(frame.Submitted, frame.Completed)))
                },
                readbackMs = Distribution(readback),
                peak,
                exportMs,
                scope = "Real studio window and silent PCM device clock. Drawn means unique Skia draws with synchronous GPU completion, " +
                    "not display scan-out. On-time means the audio clock is inside the target frame at completion. " +
                    "Readback is a separate 1080p Skia copy. Memory is the desktop process high water mark. " +
                    "Cold and warm refer to the same generated project on first open and reopen."
            }));
        }
    }

    private static double Readback(GRContext? context, Action<SKCanvas> render)
    {
        var info = new SKImageInfo(1920, 1080);
        using var surface = context is null ? SKSurface.Create(info) : SKSurface.Create(context, false, info);
        render(surface.Canvas);
        context?.Flush(submit: true, synchronous: true);
        using var pixels = new SKBitmap(info);
        var start = Stopwatch.GetTimestamp();
        if (!surface.ReadPixels(info, pixels.GetPixels(), pixels.RowBytes, 0, 0))
        {
            throw new InvalidOperationException("ReadPixels");
        }
        return Milliseconds(start, Stopwatch.GetTimestamp());
    }

    private static double Milliseconds(long start, long end) => Math.Round(Stopwatch.GetElapsedTime(start, end).TotalMilliseconds, 3);

    private static object Distribution(IEnumerable<double> source)
    {
        var values = source.Order().ToArray();
        double? At(double fraction) => values.Length == 0 ? null : Math.Round(values[(int)Math.Ceiling(fraction * values.Length) - 1], 3);
        return new { count = values.Length, p05 = At(.05), p50 = At(.5), p95 = At(.95), max = At(1) };
    }
}
