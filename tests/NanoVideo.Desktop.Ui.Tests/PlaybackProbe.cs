using System.Diagnostics;
using System.Globalization;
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
using NanoVideo.Desktop.Workbench;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private static double? StallGap(PreviewSample[] frames, long blocked, long resumed)
    {
        if (blocked == 0)
        {
            return null;
        }
        var previous = blocked;
        var gap = 0d;
        foreach (var time in frames.Select(f => f.Completed).Where(t => t > blocked && t < resumed).Order().Append(resumed))
        {
            gap = Math.Max(gap, Milliseconds(previous, time));
            previous = time;
        }
        return gap;
    }

    private const int FPS = 60;
    private const int SEEK_COUNT = 37;

    private static void ConfigureProbeApp()
    {
        var app = AppBuilder.Configure<App>().UsePlatformDetect();
        if (OperatingSystem.IsWindows() && WindowsComposition is { Length: > 0 } name)
        {
            if (!Enum.TryParse<Win32CompositionMode>(name, true, out var mode) || !Enum.IsDefined(mode))
            {
                throw new ArgumentException($"Unknown Win32 composition mode: {name}.");
            }
            // Compare system compositor clocks without changing the renderer or silently falling back.
            app.With(new Win32PlatformOptions
            {
                CompositionMode = [mode],
                RenderingMode = [Win32RenderingMode.AngleEgl]
            });
        }
        app.SetupWithoutStarting();
    }

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--window-only"] or ["--window-only", "--long"])
        {
            return MeasureWindow(args.Length == 1 ? 30 : 600);
        }
        var fullHd = args is ["--fhd", "--sequential", ..] && !args.Contains("--trusted-case");
        if (fullHd)
        {
            args[0] = "--uhd";
        }
        if (args is ["--prepare-mixed", var videoPath, var destination])
        {
            return PrepareMixedAsync(videoPath, destination).GetAwaiter().GetResult();
        }
        var previewFps = 0;
        var sourceEnd = 0d;
        var gpuVideo = args is ["--gpu-video", _, "1080" or "2160"];
        var silentClock = args.Contains("--silent-clock");
        var coldOnly = args.Contains("--cold-only");
        var warmOnly = args.Contains("--warm-only");
        var stallOptions = args.Where(arg => arg.StartsWith("--ui-stall-ms=", StringComparison.Ordinal)).ToArray();
        var uiStallMs = 0;
        var rounds = args.Contains("--full") ? 30 : SCRUB_ROUNDS;
        var scrub = args is ["--trusted-case", "--scrub", ..] &&
            args.Skip(2).All(option => option is "--no-wait" or "--resume");
        var rangeProbe = args is ["--trusted-case" or "--uhd", "--scrub-range", _, ..] &&
            double.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out sourceEnd) && double.IsFinite(sourceEnd) &&
            args.Skip(3).All(arg => arg is "--full" or "--no-wait" or "--particles" or "--feedback" ||
                arg == "--silent-clock" && args[0] == "--uhd" ||
                arg.StartsWith("--rounds=", StringComparison.Ordinal) && int.TryParse(arg.AsSpan(9), out rounds) && rounds > 0);
        if (!gpuVideo && !rangeProbe && !scrub && args is not (["--windows-textures"] or ["--quality-check"] or ["--quality-menu", _] or ["--trusted-case", "--profile" or "--compare-cache"]) &&
            (coldOnly && warmOnly || !TryReadFrameRate(args, out previewFps) ||
                stallOptions.Length != 0 && (stallOptions.Length != 1 ||
                    !int.TryParse(stallOptions[0].AsSpan("--ui-stall-ms=".Length), NumberStyles.None,
                        CultureInfo.InvariantCulture, out uiStallMs) || uiStallMs <= 0 ||
                    !args.Contains("--sequential") || !args.Contains("--full") || previewFps != 0 ||
                    args.Any(arg => arg is "--quarter" or "--half" or "--auto")) ||
                silentClock && (!args.Contains("--uhd") || !args.Contains("--sequential") || args.Contains("--trusted-case")) ||
                args.Any(arg => !arg.StartsWith("--fps=", StringComparison.Ordinal) &&
                    !arg.StartsWith("--ui-stall-ms=", StringComparison.Ordinal) && arg is not ("--quick" or
                    "--export" or "--half" or "--quarter" or "--full" or "--auto" or "--uhd" or "--long" or
                    "--cold-only" or "--warm-only" or "--no-wait" or "--trusted-case" or "--sequential" or "--silent-clock"))))
        {
            Console.Error.WriteLine("PlaybackProbe [--quick|--long] [--cold-only|--warm-only] [--export] [--uhd|--trusted-case] [--sequential] [--silent-clock (generated UHD only)] [--no-wait] [--full|--half|--quarter|--auto] [--fps=0|15|24|25|30|50|60] | --trusted-case [--profile|--compare-cache|--scrub [--no-wait] [--resume]] | (--trusted-case|--uhd) --scrub-range <sourceSeconds> [--full] [--rounds=N] [--particles] [--feedback] [--no-wait] [--silent-clock (generated UHD only)] | --quality-check | --quality-menu <directory>");
            Console.Error.WriteLine("PlaybackProbe --prepare-mixed <4K60 video> <new directory> (requires NANOVIDEO_TRUSTED_CASE)");
            Console.Error.WriteLine("PlaybackProbe --window-only [--long] runs a silent visual without a project or producer.");
            Console.Error.WriteLine("Use --ui-stall-ms=100 with --sequential --full --fps=0 to test independent presentation.");
            Console.Error.WriteLine("Use --fhd --sequential for the three-pass 1080p control, or --windows-textures for D3D11 output checks.");
            return 2;
        }
        var root = Directory.CreateTempSubdirectory("nv-playback-");
        using var quit = new CancellationTokenSource(TimeSpan.FromMinutes(18));
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(17));
        try
        {
            if (args is ["--windows-textures"])
            {
                return VerifyWindowsTextures();
            }
            if (args is ["--quality-check"])
            {
                return VerifyQualityAsync(root.FullName, timeout.Token).GetAwaiter().GetResult();
            }
            if (args is ["--trusted-case", "--profile"])
            {
                return ProfileCaseAsync(root.FullName, timeout.Token).GetAwaiter().GetResult();
            }
            ConfigureProbeApp();
            using var activity = OperatingSystem.IsMacOS() ? new PlaybackProbeActivity(rangeProbe || scrub) : null;
            var seconds = args.Contains("--long") ? 600 : args.Contains("--quick") ? 3 : 30;
            var external = args.Contains("--trusted-case");
            var project = gpuVideo ? PrepareVideo(root.FullName, args[1], int.Parse(args[2], CultureInfo.InvariantCulture)) :
                external ? CopyReviewedCase(root.FullName, seconds) :
                Prepare(root.FullName, args.Contains("--uhd") ? 3 : 0, Math.Max(32, seconds + 2), silentClock, fullHd);
            if (rangeProbe && args.Contains("--feedback"))
            {
                project = AddFeedbackStress(project);
            }
            if (rangeProbe && args.Contains("--particles"))
            {
                project = AddParticleStress(project);
            }
            var local = Directory.CreateDirectory(Path.Combine(root.FullName, "local")).FullName;
            // Grant trust only to generated probes or explicitly reviewed copies in temporary settings. Preserve workbench preferences.
            var trust = new ScriptTrust();
            trust.Open(local, project.Path);
            trust.Grant(true);
            var host = new StudioHost(local);
            if (Environment.GetEnvironmentVariable("NANOVIDEO_TEST_PREVIEW_CACHE_MIB") is { Length: > 0 } budget)
            {
                if (!int.TryParse(budget, out var value) || value != PreviewGpuCache.Normalize(value))
                {
                    throw new ArgumentOutOfRangeException(nameof(budget));
                }
                host.Configure(host.Settings with { PreviewGpuCacheMiB = value });
            }
            var window = App.CreateMainWindow();
            window.Width = 1512;
            window.Height = 920;
            if (gpuVideo || rangeProbe || args.Contains("--sequential") || args.Contains("--scrub"))
            {
                // Keep focus with the active app so shortcuts cannot pause a long run.
                window.ShowActivated = false;
                window.CanResize = false;
            }
            var studio = new StudioController(window, host);
            var result = 1;
            window.Opened += async (_, _) =>
            {
                try
                {
                    window.ShowPanel(WorkbenchPanel.Preview);
                    await Task.Delay(350, timeout.Token);
                    if (gpuVideo)
                    {
                        await VerifyVideoWindowAsync(window, studio, project, timeout.Token);
                    }
                    else if (args is ["--quality-menu", var directory])
                    {
                        await VerifyMenuAsync(window, studio, host, directory, timeout.Token);
                    }
                    else if (args is ["--trusted-case", "--compare-cache"])
                    {
                        await CompareCacheAsync(window, project, timeout.Token);
                    }
                    else if (rangeProbe)
                    {
                        await MeasureScrubRangeAsync(window, studio, project, sourceEnd, args.Contains("--full"),
                            rounds, !args.Contains("--no-wait"), timeout.Token);
                    }
                    else if (scrub)
                    {
                        await MeasureScrubbingAsync(window, studio, project, !args.Contains("--no-wait"),
                            args.Contains("--resume"), timeout.Token);
                    }
                    else
                    {
                        PreviewQuality? quality = args.Contains("--quarter") ? PreviewQuality.Quarter :
                            args.Contains("--half") ? PreviewQuality.Half : args.Contains("--auto") ? PreviewQuality.Auto :
                            args.Contains("--full") ? PreviewQuality.Full : null;
                        await MeasureAsync(window, studio, project.Path, args.Contains("--quick"), args.Contains("--export"),
                            quality, seconds, !args.Contains("--no-wait"), args.Contains("--sequential"), external, previewFps,
                            coldOnly, warmOnly, uiStallMs, timeout.Token);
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
            WriteWindowsOutputCounts();
        }
    }

    private static async Task MeasureAsync(MainWindow window, StudioController studio, string path, bool quick,
        bool export, PreviewQuality? selected, int playSeconds, bool waitForGpu, bool sequential, bool external,
        int previewFps, bool coldOnly, bool warmOnly, int uiStallMs, CancellationToken token)
    {
        var panel = (PreviewPanel)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body.Content!;
        var transport = (PlaybackViewModel)panel.DataContext!;
        var cadence = previewFps == 0 ? FPS : previewFps;
        if (sequential && previewFps == 0)
        {
            // Ignore accidental ruler seeks in this automated window. Keep the title bar and close button active.
            window.Title = $"NanoVideo · Automated playback benchmark · {playSeconds} s";
            window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Timeline).Body.IsHitTestVisible = false;
        }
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
        long cacheLimit = 0;
        long cachePeak = 0;
        long cacheUsage = -1;
        string? backend = null;
        var inspect = false;
        TaskCompletionSource<PreviewSample>? completion = null;
        void ConfigureSample(PreviewSample sample)
        {
            sample.WaitForGpu = waitForGpu;
            if (sample.Index % FPS == 0)
            {
                sample.Inspect = (context, draw) =>
                {
                    if (context is not null)
                    {
                        cacheLimit = context.GetResourceCacheLimit();
                        context.GetResourceCacheUsage(out _, out var bytes);
                        cachePeak = Math.Max(cachePeak, bytes);
                        Volatile.Write(ref cacheUsage, bytes);
                    }
                };
            }
        }
        studio.ConfigureBufferedSample = ConfigureSample;
        studio.PreviewRequested += sample =>
        {
            frames.Add(sample);
            if (!sample.Background)
            {
                ConfigureSample(sample);
            }
            if (sample.Index == target && sample.Render.Exact && sample.Render.OutputDivisor == PausedDivisor(quality) &&
                completion is { } next)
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
                if (external)
                {
                    var started = Stopwatch.GetTimestamp();
                    while (!completion.Task.IsCompleted && Stopwatch.GetElapsedTime(started).TotalSeconds < 180)
                    {
                        await Task.WhenAny(completion.Task, Task.Delay(250, token));
                        token.ThrowIfCancellationRequested();
                        if (transport.CanRetryPreview && !transport.CanPlay)
                        {
                            throw new InvalidOperationException($"Preview failed at {index}. {transport.Status} {transport.EmptyPreview}");
                        }
                    }
                    if (!completion.Task.IsCompleted)
                    {
                        throw new TimeoutException();
                    }
                }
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

        var count = sequential ? 0 : quick ? 5 : SEEK_COUNT;
        foreach (var (phase, duration, reportPhase) in PlaybackWindow.Runs(playSeconds, coldOnly, warmOnly))
        {
            cachePeak = 0;
            Volatile.Write(ref cacheUsage, -1);
            using var memory = new PreviewBenchmarkMemory();
            frames.Clear();
            var start = Stopwatch.GetTimestamp();
            var file = ProjectStore.Open(path);
            var opened = Stopwatch.GetTimestamp();
            var first = await WaitForFrame(0, () => studio.Attach(file));
            var firstFrameMs = Milliseconds(start, first.Completed);
            var firstPipeline = transport.Editor.Pipeline;
            var stable = await WaitForStablePreviewAsync(studio, transport, frames, token);
            var startupState = new
            {
                stableFrameMs = Milliseconds(start, stable.Completed),
                readyMs = Milliseconds(start, Stopwatch.GetTimestamp()),
                attempts = frames.Count,
                firstFrameReplaced = first != stable,
                pipelineReplaced = firstPipeline != transport.Editor.Pipeline
            };
            var originalDuration = transport.Range.Duration;
            if (previewFps != 0)
            {
                if (phase == "cold")
                {
                    await SelectFrameRateAsync(panel, previewFps, token);
                }
                VerifyTimeline(studio, transport, file, originalDuration, previewFps, quality);
            }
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
            for (var i = 0; !sequential && i < 5; i++)
            {
                var frame = 45L + 90 * i;
                await WaitForFrame(frame, () => transport.Seek((frame + .25) / FPS));
            }
            inspect = false;
            if (!sequential)
            {
                await WaitForFrame(0, () => transport.Seek(0));
            }
            frames.Clear();
            var workingSet = new List<long>();
            var cacheSamples = new List<long?>();
            var componentMemory = new List<Task<long?>>();
            var evidence = Environment.GetEnvironmentVariable("NANOVIDEO_PLAYBACK_EVIDENCE");
            using var trace = reportPhase && !string.IsNullOrWhiteSpace(evidence)
                ? new PlaybackProbeTrace(studio, duration, transport.Editor.Pipeline?.ActivePreviewGpu)
                : null;
            const int MEMORY_INTERVAL_SECONDS = 10;
            var allocated = GC.GetTotalAllocatedBytes();
            var fullCollections = GC.CollectionCount(GC.MaxGeneration);
            var initialRequests = transport.Editor.Pipeline?.ComponentRequestCount ?? 0;
            var playing = Stopwatch.GetTimestamp();
            long blocked = 0;
            long resumed = 0;
            transport.Toggle();
            while (transport.Position < 1 + duration + .15)
            {
                if (uiStallMs > 0 && reportPhase && blocked == 0 && transport.Position >= 1.5 &&
                    frames.Count(frame => frame.Submitted != 0 && frame.Completed == 0 && frame.Discarded == 0) >= 5)
                {
                    // Withhold UI callbacks while the render thread and audio clock stay live.
                    blocked = Stopwatch.GetTimestamp();
                    if (token.WaitHandle.WaitOne(uiStallMs))
                    {
                        token.ThrowIfCancellationRequested();
                    }
                    resumed = Stopwatch.GetTimestamp();
                }
                if (transport.Position >= 1 + workingSet.Count * MEMORY_INTERVAL_SECONDS)
                {
                    workingSet.Add(Environment.WorkingSet);
                    var cache = Volatile.Read(ref cacheUsage);
                    cacheSamples.Add(cache < 0 ? null : cache);
                    var pid = transport.Editor.Pipeline?.ComponentWorkerProcessId;
                    componentMemory.Add(pid.HasValue ? Task.Run(() => PlaybackProbeTrace.WorkerMemory(pid.Value), token) : Task.FromResult<long?>(null));
                }
                if (!transport.Playing || Stopwatch.GetElapsedTime(playing).TotalSeconds > duration + 15)
                {
                    break;
                }
                await Task.Delay(35, token);
            }
            var elapsed = Stopwatch.GetElapsedTime(playing).TotalSeconds;
            var reached = transport.Position;
            var audioEmptyTransitions = studio.AudioEmptyTransitions;
            trace?.Dispose();
            if (!transport.Playing || !PlaybackWindow.CompletedRun(duration, elapsed, reached))
            {
                var covered = (int)Math.Floor(Math.Min(elapsed, reached)) - 1;
                if (evidence is { Length: > 0 } && covered > 0)
                {
                    WriteFrameEvidence(evidence, quality, phase + "-partial", frames.ToArray(),
                        Math.Min(covered, duration), playing, cadence);
                    trace?.Write(evidence, quality, phase + "-partial", frames, playing, cadence);
                }
                studio.FlushConsole();
                var error = studio.ConsoleModel.Latest is { Error: true } latest ? latest.Message : transport.Status;
                throw new InvalidOperationException(
                    $"Incomplete {phase} playback. Target {duration}s after warmup, position {reached:F3}s, " +
                    $"elapsed {elapsed:F3}s, playing {transport.Playing}, first frame {firstFrameMs:F1}ms, " +
                    $"startup {startupState}, preparing {studio.PreparingPreview}. {error}");
            }
            var playbackRequests = frames.Count;
            var allocatedBytes = GC.GetTotalAllocatedBytes() - allocated;
            var collections = GC.CollectionCount(GC.MaxGeneration) - fullCollections;
            var componentRequests = (transport.Editor.Pipeline?.ComponentRequestCount ?? 0) - initialRequests;
            transport.Toggle();
            await studio.PauseCompletion.WaitAsync(token);
            var stopped = transport.Position;
            await Task.Delay(150, token);
            if (!reportPhase)
            {
                continue;
            }
            var startup = frames.Take(playbackRequests).Where(sample => sample.Index >= 0 && sample.Index < FPS).ToArray();
            var measured = frames.Take(playbackRequests)
                .Where(frame => frame.Index >= FPS && frame.Index < FPS * (1 + duration)).ToArray();
            var rendered = measured.Where(frame => frame.Completed > 0).DistinctBy(frame => frame.Index).ToArray();
            // Exclude a draw already in progress at the time of the stall.
            var duringStall = uiStallMs == 0 ? [] : rendered.Where(frame => frame.Submitted > 0 &&
                frame.Submitted <= blocked && frame.Completed < resumed &&
                frame.DrawStarted >= blocked + Stopwatch.Frequency / FPS).ToArray();
            var produced = uiStallMs == 0 ? [] : rendered.Where(frame => frame.Requested >= blocked &&
                frame.Submitted >= frame.Requested && frame.DrawStarted >= frame.Submitted && frame.Completed < resumed).ToArray();
            if (previewFps != 0)
            {
                VerifySchedule(frames.Take(playbackRequests), cadence, "start");
                if (rendered.Length == 0)
                {
                    throw new InvalidOperationException($"No {cadence} fps frame reached the canvas during the measurement.");
                }
            }
            var offsets = rendered.Select(frame => OffsetMs(frame, cadence)).ToArray();
            var statuses = rendered.Select(frame => WindowStatus(frame, cadence)).ToArray();
            var onTimeCount = statuses.Count(status => status == "on-time");
            var frameGaps = rendered.Zip(rendered.Skip(1),
                (a, b) => (b.Completed - a.Completed) * 1000d / Stopwatch.Frequency).ToArray();
            var onTime = rendered.Where((_, i) => statuses[i] == "on-time")
                .Select(sample => SlotOf(sample.Index, cadence)).Order().ToArray();
            var peak = memory.Report();
            if (evidence is { Length: > 0 })
            {
                WriteFrameEvidence(evidence, quality, phase, measured, duration, playing, cadence);
                trace?.Write(evidence, quality, phase, frames.Take(playbackRequests), playing, cadence);
            }
            var controls = previewFps == 0 ? null : await VerifyFrameRateControlsAsync(panel, studio, file, frames,
                playbackRequests, stopped, previewFps, originalDuration, quality, WaitForFrame, token);
            var exportMs = (double?)null;
            if (export)
            {
                var output = Path.Combine(Path.GetDirectoryName(path)!, phase + ".mp4");
                var begin = Stopwatch.GetTimestamp();
                await VideoExport.RunAsync(file, output, token, trusted: true);
                exportMs = Milliseconds(begin, Stopwatch.GetTimestamp());
            }
            var viewport = panel.GetVisualDescendants().OfType<SkiaFrameView>().Single().Bounds;
            var report = new
            {
                phase,
                os = RuntimeInformation.OSDescription,
                architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                processors = Environment.ProcessorCount,
                backend,
                shaderBackend = rendered.FirstOrDefault()?.Render.Backend?.ToString(),
                canvas = $"{file.Document.Width}x{file.Document.Height}",
                tracks = file.Document.Sequence.Tracks.Length,
                playbackClock = transport.Editor.Pipeline?.Mix.HasAudio == true ? "audio" : "monotonic",
                waitForGpu,
                cacheLimitBytes = cacheLimit,
                sampledCachePeakBytes = cachePeak,
                external,
                replayedFrames = rendered.Sum(frame => frame.Render.ReplayedFrames),
                omittedHistoryLayers = rendered.Sum(frame => frame.Render.OmittedHistoryLayers),
                rasterInputMs = Distribution(rendered.Select(frame => frame.Render.RasterInput.TotalMilliseconds)),
                directVideoInputs = rendered.Sum(frame => frame.Render.DirectVideoInputs),
                checkpointBytes = rendered.Select(frame => frame.Render.CheckpointBytes).DefaultIfEmpty().Max(),
                windowDpiScale = window.RenderScaling,
                viewportPixels = new[] { Math.Round(viewport.Width * window.RenderScaling),
                    Math.Round(viewport.Height * window.RenderScaling) },
                quality = quality.ToString(),
                simplifiedFrames = measured.Count(frame => frame.Render.Simplified),
                previewScale = rendered.GroupBy(frame => 1d / frame.Render.OutputDivisor)
                    .ToDictionary(group => group.Key, group => group.Count()),
                transfers = SummarizeTransfers(rendered),
                proxyHits = rendered.Sum(frame => frame.Render.ProxyHits),
                proxyMisses = rendered.Sum(frame => frame.Render.ProxyMisses),
                pausedScale = 1d / transport.PreviewDivisor,
                projectOpenMs = Milliseconds(start, opened),
                firstFrameMs,
                startupState,
                scrubReleaseMs = Distribution(seeks),
                playback = new
                {
                    uiStall = uiStallMs == 0 ? null : new
                    {
                        startMs = blocked == 0 ? (double?)null : Milliseconds(playing, blocked),
                        blockedMs = Milliseconds(blocked, resumed),
                        lastDrawMs = duringStall.Length == 0 ? (double?)null :
                            Milliseconds(blocked, duringStall.Max(frame => frame.Completed)),
                        draws = duringStall.Select(frame => frame.Index).ToArray(),
                        producedAndDrawn = produced.Select(frame => frame.Index).ToArray(),
                        backgroundGpuDraws = produced.Count(frame => frame.Background && frame.GpuReady >= frame.Requested &&
                            frame.GpuReady <= frame.Submitted && frame.PreparedTextureUsed),
                        maxGapMs = StallGap(rendered, blocked, resumed),
                        lastNewFrameMs = produced.Length == 0 ? (double?)null : Milliseconds(blocked, produced.Max(frame => frame.Completed))
                    },
                    startSeconds = 1,
                    playSeconds = duration,
                    wallSecondsIncludingStartup = elapsed,
                    endPositionSeconds = reached,
                    allocatedBytes,
                    fullCollections = collections,
                    componentRequests,
                    workingSetBytes = workingSet,
                    componentWorkerWorkingSetBytes = await Task.WhenAll(componentMemory),
                    windowGpuResourceCacheBytes = cacheSamples,
                    audioEmptyTransitions,
                    traceEnabled = trace is not null,
                    workingSetIntervalSeconds = MEMORY_INTERVAL_SECONDS,
                    timelineFps = FPS,
                    previewFps = cadence,
                    expected = cadence * duration,
                    missedDeadlines = cadence * duration - onTimeCount,
                    mostConsecutiveMisses = PlaybackWindow.LongestMiss(cadence, cadence * (1L + duration), onTime),
                    startupSecond = SummarizePeriod(startup, cadence, 0, 1, playing),
                    minutes = Enumerable.Range(0, (duration + 59) / 60).Select(minute =>
                        SummarizePeriod(measured, cadence, 1 + minute * 60, Math.Min(60, duration - minute * 60), playing)).ToArray(),
                    timing = SummarizeTiming(measured, cadence, duration),
                    preparedTextures = rendered.Count(frame => frame.PreparedTextureUsed),
                    reusedTextures = measured.Count(frame => frame.ReusedTexture),
                    compositeMs = Distribution(measured.Where(frame => frame.CompositeReady > 0)
                        .Select(frame => frame.CompositeMilliseconds)),
                    sampledCompositeCachePeakBytes = measured.Select(frame => frame.CompositeCacheBytes).DefaultIfEmpty().Max(),
                    frameGapMs = Distribution(frameGaps),
                    gapsOverOneAndHalfFrames = frameGaps.Count(gap => PlaybackWindow.IsLongGap(gap, cadence)),
                    submitToCallbackMs = Distribution(rendered.Select(frame => Milliseconds(frame.Submitted, frame.DrawStarted))),
                    renderMs = Distribution(rendered.Select(frame => Milliseconds(frame.DrawStarted, frame.DrawFinished))),
                    drawToCompleteMs = Distribution(rendered.Select(frame => Milliseconds(frame.DrawStarted, frame.Completed))),
                    flushMs = Distribution(rendered.Select(frame => Milliseconds(frame.DrawFinished, frame.Completed))),
                    requested = measured.Length,
                    submitted = measured.Count(frame => frame.Submitted > 0),
                    drawn = rendered.Length,
                    redraws = rendered.Sum(frame => frame.Draws - 1),
                    early = statuses.Count(status => status == "early"),
                    late = statuses.Count(status => status == "late"),
                    onTime = onTimeCount,
                    audioMinusFrameMs = Distribution(offsets),
                    firstSecondOffsetMs = Distribution(offsets.Take(cadence)),
                    lastSecondOffsetMs = Distribution(offsets.TakeLast(cadence)),
                    decoder = rendered.Select(frame => frame.Render.Decoder).FirstOrDefault(value => value is not null),
                    videoReadMs = Distribution(rendered.Select(frame => frame.Render.Video.TotalMilliseconds)),
                    scriptRoundTripMs = Distribution(rendered.Select(frame => frame.Render.Script.TotalMilliseconds)),
                    shaderUploadRenderCopyMs = Distribution(rendered.Select(frame => frame.ShaderTime.TotalMilliseconds)),
                    requestToDrawMs = Distribution(rendered.Select(frame => Milliseconds(frame.Requested, frame.Completed))),
                    submitToDrawMs = Distribution(rendered.Select(frame => Milliseconds(frame.Submitted, frame.Completed)))
                },
                readbackMs = Distribution(readback),
                peak,
                exportMs,
                scope = "Studio window and playback clock. Counts unique Skia draws, " +
                    (waitForGpu ? "after GPU synchronization. " : "without a GPU wait. ") +
                    "Display scan-out is unmeasured. On-time uses the target playback interval. " +
                    "Readback is a separate 1080p Skia copy. Memory is the desktop process high water mark. " +
                    "Cold and warm refer to first open and reopen in the same window."
            };
            if (controls is null)
            {
                Console.WriteLine(JsonSerializer.Serialize(report));
                if (uiStallMs > 0 && (blocked == 0 || duringStall.Length < 2))
                {
                    throw new InvalidOperationException(blocked == 0 ? "Insufficient frame lead for the UI stall test." :
                        $"Only {duringStall.Length} prefetched frames drawn independently of the UI thread.");
                }
                if (uiStallMs >= 1000 && (produced.Length == 0 ||
                    Milliseconds(produced.Max(frame => frame.Completed), resumed) > 100))
                {
                    throw new InvalidOperationException("Playback did not sustain new frames through the UI stall.");
                }
            }
            else
            {
                var details = JsonSerializer.SerializeToNode(report)!.AsObject();
                var playback = details["playback"]!.AsObject();
                playback["missed"] = report.playback.expected - rendered.Length;
                var requests = measured.DistinctBy(sample => sample.Index).Count();
                playback["notRequested"] = report.playback.expected - requests;
                playback["undrawn"] = requests - rendered.Length;
                playback["audioSeconds"] = rendered[^1].AudioSeconds - rendered[0].AudioSeconds;
                playback["elapsedSeconds"] = Stopwatch.GetElapsedTime(rendered[0].Completed, rendered[^1].Completed).TotalSeconds;
                details["frameRateControls"] = JsonSerializer.SerializeToNode(controls);
                Console.WriteLine(details.ToJsonString());
            }
        }
    }

    private static void WriteFrameEvidence(string directory, PreviewQuality quality, string phase,
        PreviewSample[] samples, int seconds, long start, int cadence)
    {
        Directory.CreateDirectory(directory);
        var byFrame = samples.ToLookup(sample => sample.Index);
        var prefix = cadence == FPS ? $"{quality}" : $"{quality}-{cadence}fps";
        using var file = new StreamWriter(Path.Combine(directory, $"{prefix}-{phase}.csv"));
        const string HEADER = "index,status,divisor,requestedMs,submittedMs,drawMs,completedMs,audioOffsetMs,draws," +
            "videoMs,scriptMs,shaderMs,replay,compositeReadyMs,compositeMs,preparedTextureUsed,drawFinishedMs," +
            "totalGcPauseMsAtRequest,fullGcCountAtRequest,lastDrawMs,firstSelectionOffsetMs,lastSelectionOffsetMs," +
            "session,generation,slot,startedMs,workerStartedMs,preparedMs,dispatchedMs,gpuReadyMs,submittedOffsetMs," +
            "textureImportMs,magnificationMs,windowReadbackMs,usesCompletionSignal";
        file.WriteLine(HEADER);
        var emptyFields = new string(',', HEADER.Count(c => c == ',') - 1);
        for (var slot = cadence; slot < cadence * (1 + seconds); slot++)
        {
            var i = SourceAt(slot, cadence);
            var sample = byFrame[i].FirstOrDefault(s => s.Completed != 0) ?? byFrame[i].FirstOrDefault();
            if (sample is null)
            {
                file.WriteLine($"{i},missed{emptyFields}");
                continue;
            }
            var offset = OffsetMs(sample, cadence);
            var status = WindowStatus(sample, cadence);
            var render = sample.Render;
            double? At(long ticks) => ticks == 0 ? null : Milliseconds(start, ticks);
            double? SelectionOffset(double? position) => (position - slot / (double)cadence) * 1000;
            double? delta = sample.Completed == 0 ? null : offset;
            file.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{i},{status},{render.OutputDivisor},{At(sample.Requested)},{At(sample.Submitted)}," +
                $"{At(sample.DrawStarted)},{At(sample.Completed)},{delta:F4},{sample.Draws}," +
                $"{render.Video.TotalMilliseconds:F4},{render.Script.TotalMilliseconds:F4}," +
                $"{render.Shader.TotalMilliseconds:F4},{render.ReplayedFrames},{At(sample.CompositeReady)}," +
                $"{sample.CompositeMilliseconds:F4},{sample.PreparedTextureUsed},{At(sample.DrawFinished)}," +
                $"{sample.PausedAtRequest.TotalMilliseconds:F4},{sample.CollectionsAtRequest},{At(sample.LastDrawStarted)}," +
                $"{SelectionOffset(sample.FirstSelectionSeconds):F4},{SelectionOffset(sample.LastSelectionSeconds):F4}," +
                $"{sample.Session},{sample.Generation},{sample.Slot},{At(sample.Started)},{At(sample.WorkerStarted)}," +
                $"{At(sample.Prepared)},{At(sample.Dispatched)},{At(sample.GpuReady)},{SelectionOffset(sample.SubmittedAtSeconds):F4}," +
                $"{sample.TextureImport.TotalMilliseconds:F4},{sample.Magnification.TotalMilliseconds:F4}," +
                $"{sample.WindowReadback.TotalMilliseconds:F4},{sample.UsesCompletionSignal}"));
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
        return new { count = values.Length, p05 = At(.05), p50 = At(.5), p95 = At(.95), p99 = At(.99), max = At(1) };
    }
}
