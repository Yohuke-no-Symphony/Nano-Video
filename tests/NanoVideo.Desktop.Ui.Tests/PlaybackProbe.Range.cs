using System.Diagnostics;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Views;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private const int SCRUB_ROUNDS = 6;
    private const int SCRUB_MOVES = 120;
    private const int MOVE_DELAY_MS = 8;

    private static async Task MeasureScrubRangeAsync(MainWindow window, StudioController studio, ProjectFile project,
        double sourceEnd, bool full, int rounds, bool waitForGpu, CancellationToken token)
    {
        var panel = (PreviewPanel)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body.Content!;
        var model = (PlaybackViewModel)panel.DataContext!;
        var quality = full ? PreviewQuality.Full : PreviewQuality.Quarter;
        var cap = full ? 0 : 24;
        var divisor = PausedDivisor(quality);
        model.SelectPreviewFrameRate(cap);
        model.SelectQuality(quality);
        model.SimplifiedPreview = !full;
        var samples = new List<PreviewSample>();
        long windowCacheBytes = -1;
        long windowCachePeak = -1;
        void Observe(PreviewSample sample)
        {
            sample.WaitForGpu = waitForGpu;
            sample.Inspect = (context, draw) =>
            {
                if (context is not null)
                {
                    context.GetResourceCacheUsage(out _, out var bytes);
                    Volatile.Write(ref windowCacheBytes, bytes);
                    Volatile.Write(ref windowCachePeak, Math.Max(bytes, Volatile.Read(ref windowCachePeak)));
                }
            };
            samples.Add(sample);
        }
        studio.PreviewRequested += Observe;
        try
        {
            studio.Attach(project);
            await WaitForScrubFrameAsync(model, samples, 0, 0, token);
            await WaitForStablePreviewAsync(studio, model, samples, token);
            var pipeline = model.Editor.Pipeline ?? throw new InvalidOperationException("No active pipeline.");
            var start = project.Document.Range.Start;
            var duration = model.Range.Duration;
            var end = sourceEnd - start.TotalSeconds;
            if (end < 1 || end > duration)
            {
                throw new ArgumentOutOfRangeException(nameof(sourceEnd), $"Choose a source time in [{start + 1}, {start + duration}].");
            }
            var target = project.Document.FrameRate.FrameAt(end, start, duration);
            VerifyTimeline(studio, model, project, duration, cap, quality);
            samples.Clear();
            if (Environment.GetEnvironmentVariable("NANOVIDEO_TEST_SEEKS") == "1")
            {
                if (!full)
                {
                    throw new InvalidOperationException("Independent seeks require --full.");
                }
                await MeasureSeeksAsync(model, project, samples, target, rounds, waitForGpu, token);
                return;
            }
            var cold = Stopwatch.GetTimestamp();
            model.BeginScrub();
            model.Seek(end);
            var first = await WaitForScrubFrameAsync(model, samples, 0, target, token);
            var firstRelease = Stopwatch.GetTimestamp();
            var from = samples.Count;
            model.EndScrub();
            var settled = full && samples.Count == from ? first :
                await WaitForScrubFrameAsync(model, samples, from, target, token);
            if (full && !FullDetail(settled))
            {
                throw new InvalidOperationException("The settled frame lost detail.");
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                phase = "first-jump", sourceStart = start.TotalSeconds, sourceEnd, localFrame = target,
                width = project.Document.Width, height = project.Document.Height,
                tracks = project.Document.Sequence.Tracks.Length,
                timelineFps = FPS, previewFps = model.PreviewFrameRate, quality = model.Quality.ToString(),
                simplified = first.Render.Simplified, outputDivisor = first.Render.OutputDivisor,
                firstDrawMs = Milliseconds(cold, first.Completed), releaseMs = Math.Max(0, Milliseconds(firstRelease, settled.Completed)),
                sameFrameReused = first == settled,
                history = HistoryTiming(first),
                simulationMs = first.Render.Simulation.TotalMilliseconds, textMs = first.Render.Text.TotalMilliseconds,
                workerStarts = pipeline.ComponentWorkerStarts, backend = first.Render.Backend?.ToString(),
                transfers = SummarizeTransfers([first])
            }));
            using var process = Process.GetCurrentProcess();
            var sampledPeak = process.WorkingSet64;
            var gaps = new List<double>();
            var releaseTimes = new List<double>();
            var restarts = 0L;
            var emptyRounds = 0;
            var pipelineChanges = 0;
            var script = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_SCRIPT_WINDOW") == "1";
            if (script)
            {
                if (!project.Document.Scripts.Any(s => s.Path == "Assets/Editor/PreviewClock.cs"))
                {
                    throw new InvalidOperationException("The window probe requires a generated fixture.");
                }
                await studio.OpenScriptWindowAsync("PreviewClock");
                window.Workbench.FloatEditor(studio.ScriptWindows.Keys.Single());
                window.ShowPanel(WorkbenchPanel.Preview);
                window.UpdateLayout();
            }
            var timeline = PreparePointerProbe(window, model, end);
            var profile = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_NO_PROFILE") != "1";
            if (!profile)
            {
                if (!full || timeline is null)
                {
                    throw new InvalidOperationException("Unprofiled input needs --full and NANOVIDEO_TEST_POINTER.");
                }
                // Only the warmup needs frame instrumentation in the control run.
                studio.PreviewRequested -= Observe;
            }
            var inputs = new List<PlaybackPointerSample>();
            for (var round = 1; round <= rounds; round++)
            {
                samples.Clear();
                // A project reload can replace the pipeline while the window stays open.
                // Keep the old instance's counters separate from the new instance's first sample.
                var current = model.Editor.Pipeline ?? throw new InvalidOperationException("No active pipeline.");
                var changedBeforeRound = !ReferenceEquals(current, pipeline);
                pipeline = current;
                var workers = pipeline.ComponentWorkerStarts;
                var activity = pipeline.VideoActivity;
                var requests = pipeline.ComponentRequestCount;
                var started = Stopwatch.GetTimestamp();
                // Vary full-resolution landings so repeated releases do not always hit the same cached image.
                var landing = full ? end * (1 - (round * 17 % 31) / 100d) : end;
                long duringMoves;
                long released;
                int releaseIndex;
                if (timeline is null)
                {
                    model.BeginScrub();
                    for (var i = 1; i <= SCRUB_MOVES; i++)
                    {
                        model.Seek(MoveTarget(i, end, landing));
                        if (i < SCRUB_MOVES)
                        {
                            await Task.Delay(MOVE_DELAY_MS, token);
                        }
                    }
                    duringMoves = pipeline.ComponentWorkerStarts - workers;
                    released = Stopwatch.GetTimestamp();
                    releaseIndex = samples.Count;
                    model.EndScrub();
                }
                else
                {
                    (duringMoves, released, releaseIndex) = await RoutePointerAsync(window, timeline, model, round,
                        end, landing, inputs, samples, () => pipeline.ComponentWorkerStarts - workers, token);
                    // The ruler's conversion to window coordinates and back can round the least significant bits.
                    landing = inputs[^1].Position;
                }
                var releaseFrame = project.Document.FrameRate.FrameAt(landing, start, duration);
                if (!profile)
                {
                    await WaitForUnprofiledPreviewAsync(studio, model, token);
                    if (model.Position != landing || model.Playing || model.PreviewDivisor != 1 ||
                        model.ShowingSimplified || duringMoves != 0 || !ReferenceEquals(model.Editor.Pipeline, pipeline))
                    {
                        throw new InvalidOperationException($"Unprofiled round {round} did not settle on the target.");
                    }
                    continue;
                }
                // Full detail can reuse the in-flight last seek. Do not count an earlier visit to this frame.
                var fromRelease = full ? samples.FindLastIndex(s => s.Index == releaseFrame) : releaseIndex;
                var last = await WaitForScrubFrameAsync(model, samples, Math.Max(0, fromRelease), releaseFrame, token);
                await Task.Delay(80, token);
                if (model.Position != landing || model.Playing || model.PreviewDivisor != divisor || last.Render.OutputDivisor != divisor ||
                    last.Render.Simplified || !last.Render.Exact ||
                    last.Render.ProxyHits != 0 || last.Render.ProxyMisses != 0 || samples.MaxBy(s => s.Completed) != last)
                {
                    throw new InvalidOperationException($"Round {round} did not settle on the exact release target.");
                }
                var shown = samples.Where(s => s.Completed > 0 && s.Completed < released).OrderBy(s => s.Completed).ToArray();
                if (shown.Any(s => full ? !FullDetail(s) : !s.Render.Simplified || s.Render.OutputDivisor != 4))
                {
                    throw new InvalidOperationException("A drag frame used the wrong preview settings.");
                }
                // Also count waiting before the first draw and after the last. A frozen drag has one full-length gap.
                var times = shown.Select(s => s.Completed).Prepend(started).Append(released).ToArray();
                var intervals = times.Zip(times.Skip(1), Milliseconds).ToArray();
                process.Refresh();
                var changedDuringRound = !ReferenceEquals(model.Editor.Pipeline, pipeline);
                if (changedBeforeRound || changedDuringRound)
                {
                    pipelineChanges++;
                    pipeline = model.Editor.Pipeline ?? throw new InvalidOperationException("No active pipeline.");
                }
                sampledPeak = Math.Max(sampledPeak, process.WorkingSet64);
                gaps.Add(intervals.Max());
                var longest = Array.IndexOf(intervals, gaps[^1]);
                var duringGap = samples.Take(releaseIndex)
                    .Where(s => s.Submitted > times[longest] && s.Submitted <= times[longest + 1]).ToArray();
                releaseTimes.Add(Math.Max(0, Milliseconds(released, last.Completed)));
                var cache = Volatile.Read(ref windowCacheBytes);
                restarts += duringMoves;
                if (shown.Length == 0)
                {
                    emptyRounds++;
                }
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    phase = "drag", round, moves = SCRUB_MOVES, delayMs = MOVE_DELAY_MS,
                    changedBeforeRound, changedDuringRound,
                    generations = samples.Select(s => s.Generation).Distinct().Count(),
                    workingSetBytes = process.WorkingSet64,
                    windowGpuResourceCacheBytes = cache < 0 ? (long?)null : cache,
                    compositeCachePeakBytes = samples.Max(s => s.CompositeCacheBytes),
                    elapsedMs = Milliseconds(started, released), requested = releaseIndex,
                    submitted = samples.Take(releaseIndex).Count(s => s.Submitted > 0 && s.Submitted < released),
                    drawn = shown.Length, maxGapMs = gaps[^1], releaseMs = releaseTimes[^1],
                    coalesced = samples.Take(releaseIndex).Count(s => s.Started == 0),
                    releaseTiming = ReleaseTiming(last, released),
                    movedHistory = shown.Select(HistoryTiming),
                    videoMs = Distribution(shown.Select(s => s.Render.Video.TotalMilliseconds)),
                    replays = Distribution(shown.Select(s => (double)s.Render.ReplayedFrames)),
                    firstGapMs = intervals[0], lastGapMs = intervals[^1],
                    longestGap = new
                    {
                        submitted = duringGap.Length,
                        slowestPreparation = duringGap.OrderByDescending(s => s.Submitted - s.Requested).Take(1)
                            .Select(s => new
                            {
                                s.Index, elapsedMs = Milliseconds(s.Requested, s.Submitted),
                                simulationMs = s.Render.Simulation.TotalMilliseconds, textMs = s.Render.Text.TotalMilliseconds,
                                scriptMs = s.Render.Script.TotalMilliseconds, shaderMs = s.Render.Shader.TotalMilliseconds,
                                rasterMs = s.Render.RasterInput.TotalMilliseconds
                            }).SingleOrDefault(),
                        drawMs = longest < shown.Length ? Milliseconds(shown[longest].DrawStarted, times[longest + 1]) : 0
                    },
                    frameGapMs = Distribution(shown.Zip(shown.Skip(1), (a, b) => Milliseconds(a.Completed, b.Completed))),
                    inputToDrawMs = Distribution(shown.Select(s => Milliseconds(s.Requested, s.Completed))),
                    preparationMs = Distribution(shown.Select(s => Milliseconds(s.Requested, s.Submitted))),
                    renderMs = Distribution(shown.Select(s => Milliseconds(s.DrawStarted, s.Completed))),
                    videoConversions = pipeline.VideoActivity.Conversions - (changedDuringRound ? 0 : activity.Conversions),
                    randomSeeks = pipeline.VideoActivity.Seeks - (changedDuringRound ? 0 : activity.Seeks),
                    canceledReads = pipeline.VideoActivity.Canceled - (changedDuringRound ? 0 : activity.Canceled),
                    neighborHits = pipeline.VideoActivity.Hits - (changedDuringRound ? 0 : activity.Hits),
                    neighborBytes = pipeline.VideoActivity.Bytes,
                    componentRequests = pipeline.ComponentRequestCount - (changedDuringRound ? 0 : requests),
                    workerStartsDuringMove = duringMoves,
                    workerStartsThroughRelease = pipeline.ComponentWorkerStarts - (changedDuringRound ? 0 : workers),
                    releaseIndex = last.Index, outputDivisor = last.Render.OutputDivisor,
                    transfers = SummarizeTransfers(shown)
                }));
            }
            if (timeline is not null)
            {
                string? evidence = null;
                if (Environment.GetEnvironmentVariable("NANOVIDEO_PLAYBACK_EVIDENCE") is { Length: > 0 } directory)
                {
                    Directory.CreateDirectory(directory);
                    var mode = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_POINTER");
                    evidence = Path.Combine(directory, $"{quality}-{mode}-{(profile ? "profiled" : "unprofiled")}");
                }
                ReportPointerProbe(inputs, profile, rounds, evidence);
                if (full)
                {
                    await MeasureInputPauseAsync(studio, model, project, samples, rounds, profile, evidence, token);
                }
                if (!profile)
                {
                    return;
                }
            }
            if (script)
            {
                var session = studio.ScriptWindows.Values.Single();
                if (session.HasError || session.DrawCount < 2)
                {
                    throw new InvalidOperationException(session.Error ?? "The script window never redrew.");
                }
                Console.WriteLine(JsonSerializer.Serialize(new { phase = "script-window", session.DrawCount }));
            }
            var cachePeak = Volatile.Read(ref windowCachePeak);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                phase = "drag-summary", waitForGpu, sampledPeakBytes = sampledPeak, rounds, full, emptyRounds, workerStartsDuringMove = restarts,
                windowGpuResourceCachePeakBytes = cachePeak < 0 ? (long?)null : cachePeak,
                pipelineChanges, medianMaxGapMs = Median(gaps), medianReleaseMs = Median(releaseTimes),
                maxGapMs = Distribution(gaps), releaseMs = Distribution(releaseTimes),
                scope = timeline is null
                    ? "UI-thread transport seeks. Distinct window draw completions, including both edge gaps."
                    : "Routed ruler events. Distinct window draw completions, including both edge gaps."
            }));
            if (!full)
            {
                if (timeline is not null && model.Position != end)
                {
                    var previous = samples.Count;
                    model.Seek(end);
                    if (samples.Count != previous)
                    {
                        await WaitForScrubFrameAsync(model, samples, previous, target, token);
                    }
                }
                await VerifyRangeQualityAsync(panel, model, samples, end, target, token);
            }
            if (emptyRounds != 0 || restarts != 0)
            {
                throw new InvalidOperationException("No intermediate frames or a component worker restarted during movement.");
            }
        }
        finally
        {
            studio.PreviewRequested -= Observe;
        }
    }

    private static bool FullDetail(PreviewSample sample) =>
        sample.Render is { OutputDivisor: 1, Divisor: 1, Simplified: false, Exact: true, ProxyHits: 0, ProxyMisses: 0 };

    private static object ReleaseTiming(PreviewSample sample, long released) => new
    {
        waitForPreviousMs = Math.Max(0, Milliseconds(released, sample.Started)),
        evaluationMs = Milliseconds(sample.Started, sample.Submitted),
        workerMs = Elapsed(sample.WorkerStarted, sample.Prepared),
        workerToUiMs = Elapsed(sample.Prepared, sample.Dispatched),
        gpuReadyToSubmitMs = Elapsed(sample.GpuReady, sample.Submitted),
        dispatchMs = Milliseconds(sample.Submitted, sample.DrawStarted),
        uiRecordMs = Elapsed(sample.Submitted, sample.UiRecorded),
        recordToDrawMs = Elapsed(sample.UiRecorded, sample.DrawStarted),
        drawMs = Milliseconds(sample.DrawStarted, sample.DrawFinished),
        gpuMs = Milliseconds(sample.DrawFinished, sample.Completed),
        prefetchMs = sample.Render.ScrubPrefetch.TotalMilliseconds, videoMs = sample.Render.Video.TotalMilliseconds,
        scriptMs = sample.Render.Script.TotalMilliseconds,
        simulationMs = sample.Render.Simulation.TotalMilliseconds,
        shaderMs = sample.Render.Shader.TotalMilliseconds,
        startedBeforeRelease = sample.Started < released, sample.ReusedScrub,
        history = HistoryTiming(sample),
        sample.Render.ReplayedFrames, sample.Render.CheckpointBytes, sample.Render.ScrubHits
    };

    private static object HistoryTiming(PreviewSample sample)
    {
        var render = sample.Render;
        return new
        {
            sample.Index, scriptMs = render.Script.TotalMilliseconds, render.ScriptCalls,
            simulationMs = render.Simulation.TotalMilliseconds, render.ParticleSteps, render.ParticleRestores,
            render.ParticlePeakCheckpointBytes, particleInputMs = render.ParticleInputs.TotalMilliseconds,
            render.ParticleInputSamples, render.ParticleInputReuses, render.FeedbackRestores,
            render.FeedbackSteps, feedbackMs = render.FeedbackReplay.TotalMilliseconds,
            feedbackScriptMs = render.FeedbackScripts.TotalMilliseconds, render.FeedbackScriptCalls,
            render.OmittedHistoryLayers, render.OmittedDrawCommands, render.OmittedParticleLayers,
            feedbackCheckpointBytes = render.CheckpointBytes, videoHits = render.ScrubHits,
            videoWaitMs = render.ScrubVideoWait.TotalMilliseconds, render.PrefetchReadyOnDemand,
            videoReads = render.VideoReads(sample.Requested)
        };
    }

    private static object SummarizeTransfers(PreviewSample[] shown) => new
    {
        windowBackends = shown.Select(s => s.WindowBackend).Distinct().ToArray(),
        gpuComposed = shown.Count(s => s.Render.GpuCompose > TimeSpan.Zero),
        gpuPresented = shown.Count(s => s.PreparedTextureUsed && s.Render.GpuCompose > TimeSpan.Zero),
        gpuComposeMs = Distribution(shown.Select(s => s.Render.GpuCompose.TotalMilliseconds)),
        textureImportMs = Distribution(shown.Where(s => s.TextureImport > TimeSpan.Zero)
            .Select(s => s.TextureImport.TotalMilliseconds)),
        magnificationMs = Distribution(shown.Where(s => s.Magnification > TimeSpan.Zero)
            .Select(s => s.Magnification.TotalMilliseconds)),
        windowReadbackMs = Distribution(shown.Where(s => s.WindowReadback > TimeSpan.Zero)
            .Select(s => s.WindowReadback.TotalMilliseconds)),
        gpuVideoFrames = shown.Sum(s => s.Render.GpuVideoFrames),
        cpuVideoFrames = shown.Sum(s => s.Render.CpuVideoFrames),
        decoders = shown.Select(s => s.Render.Decoder).OfType<string>().Distinct().ToArray(),
        sharedInputBytes = shown.Sum(s => s.Render.Transfers.SharedInputBytes),
        sharedOutputBytes = shown.Sum(s => s.Render.Transfers.SharedOutputBytes),
        fallback = shown.Select(s => s.Render.Transfers.TextureFallbackReason ?? s.Render.VideoFallbackReason)
            .OfType<string>().Distinct().ToArray(),
        uploadedBytes = shown.Sum(s => s.Render.Transfers.UploadedBytes),
        reusedBytes = shown.Sum(s => s.Render.Transfers.ReusedBytes),
        readbackBytes = shown.Sum(s => s.Render.Transfers.ReadbackBytes),
        imageInputHits = shown.Sum(s => s.Render.ImageInputHits),
        uploadPreparationMs = Distribution(shown.Select(s => s.Render.Transfers.UploadPreparation.TotalMilliseconds)),
        fenceWaitMs = Distribution(shown.Select(s => s.Render.Transfers.FenceWait.TotalMilliseconds))
    };

    private static async Task VerifyRangeQualityAsync(PreviewPanel panel, PlaybackViewModel model,
        List<PreviewSample> samples, double end, long target, CancellationToken token)
    {
        var evidence = Environment.GetEnvironmentVariable("NANOVIDEO_PLAYBACK_EVIDENCE");
        foreach (var simplified in new[] { false, true })
        {
            model.SimplifiedPreview = simplified;
            foreach (var quality in new[] { PreviewQuality.Full, PreviewQuality.Half, PreviewQuality.Quarter, PreviewQuality.Auto })
            {
                var paused = PausedDivisor(quality);
                var from = samples.Count;
                var previous = model.PreviewDivisor;
                model.SelectQuality(quality);
                // Full and paused Auto can share the same exact frame.
                var switched = previous == paused && samples.Count == from ? samples[^1] :
                    await WaitForScrubFrameAsync(model, samples, from, target, token);
                Verify(switched, paused, false, true);
                if (!simplified && !string.IsNullOrEmpty(evidence))
                {
                    Directory.CreateDirectory(evidence);
                    CaptureVisual(panel, Path.Combine(evidence, $"paused-{quality}.png"));
                }
                from = samples.Count;
                model.BeginScrub();
                model.Seek(end);
                var moving = await WaitForScrubFrameAsync(model, samples, from, target, token);
                var expected = quality == PreviewQuality.Auto ? 2 : paused;
                Verify(moving, expected, simplified, expected == 1 && !simplified);
                from = samples.Count;
                model.EndScrub();
                var stopped = moving.Render.Exact && samples.Count == from ? moving :
                    await WaitForScrubFrameAsync(model, samples, from, target, token);
                Verify(stopped, paused, false, true);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    phase = "same-frame", quality = quality.ToString(), simplified, target,
                    paused = switched.Render.OutputDivisor, drag = moving.Render.OutputDivisor,
                    released = stopped.Render.OutputDivisor, freshDraw = stopped != moving
                }));
            }
        }
        // A single dispatch cycle changes quality and simplification. Only the final combination may be submitted.
        samples.Clear();
        model.BeginScrub();
        model.Seek(end);
        model.SelectQuality(PreviewQuality.Half);
        model.SimplifiedPreview = false;
        model.SelectQuality(PreviewQuality.Quarter);
        var current = await WaitForScrubFrameAsync(model, samples, 0, target, token);
        Verify(current, 4, false, false);
        var submitted = samples.Count(s => s.Submitted != 0);
        if (samples.Count < 2 || current != samples[^1] || submitted != 1)
        {
            throw new InvalidOperationException("An obsolete combination was submitted during the quality switch.");
        }
        var release = samples.Count;
        model.EndScrub();
        Verify(await WaitForScrubFrameAsync(model, samples, release, target, token), 4, false, true);
        Console.WriteLine(JsonSerializer.Serialize(new { phase = "switch", requested = release, submitted, target }));

        void Verify(PreviewSample sample, int divisor, bool simplified, bool exact)
        {
            if (model.Position != end || model.Playing || sample.Index != target || model.PreviewDivisor != divisor ||
                sample.Render.OutputDivisor != divisor || model.ShowingSimplified != simplified ||
                sample.Render.Simplified != simplified || sample.Render.Exact != exact ||
                exact && (sample.Render.ProxyHits != 0 || sample.Render.ProxyMisses != 0))
            {
                throw new InvalidOperationException($"Unexpected frame at {target}, quality {model.Quality}, " +
                    $"sample {sample.Index}/{sample.Render.OutputDivisor}, simplified {sample.Render.Simplified}, " +
                    $"exact {sample.Render.Exact}, proxies {sample.Render.ProxyHits}/{sample.Render.ProxyMisses}, " +
                    $"model {model.Position}/{model.PreviewDivisor}, playing {model.Playing}, simplified {model.ShowingSimplified}.");
            }
        }
    }

    private static int PausedDivisor(PreviewQuality quality) => quality switch
    {
        PreviewQuality.Half => 2,
        PreviewQuality.Quarter => 4,
        _ => 1
    };

    private static double Median(List<double> samples)
    {
        var ordered = samples.Order().ToArray();
        return Math.Round((ordered[(ordered.Length - 1) / 2] + ordered[ordered.Length / 2]) / 2, 3);
    }

    private static async Task<PreviewSample> WaitForScrubFrameAsync(PlaybackViewModel model, List<PreviewSample> samples,
        int from, long target, CancellationToken token, bool requireExact = false)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            if (samples.Skip(from).LastOrDefault(s => s.Index == target && s.Completed > 0 &&
                (!requireExact || s.Render.Exact)) is { } frame)
            {
                return frame;
            }
            if (model.CanRetryPreview || Stopwatch.GetElapsedTime(start) > TimeSpan.FromMinutes(2))
            {
                throw new InvalidOperationException($"No draw at {target}. {model.Status} {model.EmptyPreview}");
            }
            await Task.Delay(10, token);
        }
    }
}
