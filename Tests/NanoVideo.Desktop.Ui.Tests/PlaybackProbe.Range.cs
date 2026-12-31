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
        double sourceEnd, bool waitForGpu, CancellationToken token)
    {
        var panel = (PreviewPanel)window.Workbench.Tools.Single(tool => tool.Panel == WorkbenchPanel.Preview).Body.Content!;
        var model = (PlaybackViewModel)panel.DataContext!;
        model.SelectPreviewFrameRate(24);
        model.SelectQuality(PreviewQuality.Quarter);
        model.SimplifiedPreview = true;
        var samples = new List<PreviewSample>();
        void Observe(PreviewSample sample)
        {
            sample.WaitForGpu = waitForGpu;
            samples.Add(sample);
        }
        studio.PreviewRequested += Observe;
        try
        {
            studio.Attach(project);
            await WaitForScrubFrameAsync(model, samples, 0, 0, token);
            var pipeline = model.Editor.Pipeline ?? throw new InvalidOperationException("No active pipeline.");
            var start = project.Document.Range.Start;
            var duration = model.Range.Duration;
            var end = sourceEnd - start.TotalSeconds;
            if (end < 1 || end > duration)
            {
                throw new ArgumentOutOfRangeException(nameof(sourceEnd), $"Choose a source time in [{start + 1}, {start + duration}].");
            }
            var target = project.Document.FrameRate.FrameAt(end, start, duration);
            VerifyTimeline(studio, model, project, duration, 24, PreviewQuality.Quarter);
            samples.Clear();
            var cold = Stopwatch.GetTimestamp();
            model.BeginScrub();
            model.Seek(end);
            var first = await WaitForScrubFrameAsync(model, samples, 0, target, token);
            var firstRelease = Stopwatch.GetTimestamp();
            var from = samples.Count;
            model.EndScrub();
            var settled = await WaitForScrubFrameAsync(model, samples, from, target, token);
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                phase = "first-jump", sourceStart = start.TotalSeconds, sourceEnd, localFrame = target,
                timelineFps = FPS, previewFps = model.PreviewFrameRate, quality = model.Quality.ToString(),
                simplified = first.Render.Simplified, outputDivisor = first.Render.OutputDivisor,
                firstDrawMs = Milliseconds(cold, first.Completed), releaseMs = Milliseconds(firstRelease, settled.Completed),
                simulationMs = first.Render.Simulation.TotalMilliseconds, textMs = first.Render.Text.TotalMilliseconds,
                workerStarts = pipeline.ComponentWorkerStarts, backend = first.Render.Backend?.ToString()
            }));
            using var process = Process.GetCurrentProcess();
            var sampledPeak = process.WorkingSet64;
            var gaps = new List<double>();
            var releaseTimes = new List<double>();
            var restarts = 0L;
            var emptyRounds = 0;
            for (var round = 1; round <= SCRUB_ROUNDS; round++)
            {
                samples.Clear();
                var workers = pipeline.ComponentWorkerStarts;
                var requests = pipeline.ComponentRequestCount;
                var started = Stopwatch.GetTimestamp();
                model.BeginScrub();
                for (var i = 1; i <= SCRUB_MOVES; i++)
                {
                    // Travel to the in point and back, with no wait between the last move and release.
                    var fraction = Math.Abs(i - SCRUB_MOVES / 2) / (SCRUB_MOVES / 2d);
                    model.Seek(end * fraction);
                    if (i < SCRUB_MOVES)
                    {
                        await Task.Delay(MOVE_DELAY_MS, token);
                    }
                }
                var duringMoves = pipeline.ComponentWorkerStarts - workers;
                var released = Stopwatch.GetTimestamp();
                var releaseIndex = samples.Count;
                model.EndScrub();
                var last = await WaitForScrubFrameAsync(model, samples, releaseIndex, target, token);
                await Task.Delay(80, token);
                if (model.Position != end || model.Playing || model.PreviewDivisor != 4 || last.Render.OutputDivisor != 4 ||
                    last.Render.Simplified || !last.Render.Exact ||
                    last.Render.ProxyHits != 0 || last.Render.ProxyMisses != 0 || samples.MaxBy(s => s.Completed) != last)
                {
                    throw new InvalidOperationException($"Round {round} did not settle on the exact release target.");
                }
                var shown = samples.Where(s => s.Completed > 0 && s.Completed < released).OrderBy(s => s.Completed).ToArray();
                if (shown.Any(s => !s.Render.Simplified || s.Render.OutputDivisor != 4))
                {
                    throw new InvalidOperationException("A drag frame used the wrong preview settings.");
                }
                // Also count waiting before the first draw and after the last. A frozen drag has one full-length gap.
                var times = shown.Select(s => s.Completed).Prepend(started).Append(released).ToArray();
                var intervals = times.Zip(times.Skip(1), Milliseconds).ToArray();
                process.Refresh();
                sampledPeak = Math.Max(sampledPeak, process.WorkingSet64);
                gaps.Add(intervals.Max());
                var longest = Array.IndexOf(intervals, gaps[^1]);
                var duringGap = samples.Take(releaseIndex)
                    .Where(s => s.Submitted > times[longest] && s.Submitted <= times[longest + 1]).ToArray();
                releaseTimes.Add(Milliseconds(released, last.Completed));
                restarts += duringMoves;
                if (shown.Length == 0)
                {
                    emptyRounds++;
                }
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    phase = "drag", round, moves = SCRUB_MOVES, delayMs = MOVE_DELAY_MS,
                    elapsedMs = Milliseconds(started, released), requested = releaseIndex,
                    submitted = samples.Take(releaseIndex).Count(s => s.Submitted > 0 && s.Submitted < released),
                    drawn = shown.Length, maxGapMs = gaps[^1], releaseMs = releaseTimes[^1],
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
                    componentRequests = pipeline.ComponentRequestCount - requests,
                    workerStartsDuringMove = duringMoves, workerStartsThroughRelease = pipeline.ComponentWorkerStarts - workers,
                    releaseIndex = last.Index, outputDivisor = last.Render.OutputDivisor,
                    transfers = SummarizeTransfers(shown)
                }));
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                phase = "drag-summary", waitForGpu, sampledPeakBytes = sampledPeak, rounds = SCRUB_ROUNDS, emptyRounds, workerStartsDuringMove = restarts,
                medianMaxGapMs = Median(gaps), medianReleaseMs = Median(releaseTimes),
                scope = "UI-thread transport seeks. Distinct window draw completions, including both edge gaps."
            }));
            await VerifyRangeQualityAsync(panel, model, samples, end, target, token);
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

    private static object SummarizeTransfers(PreviewSample[] shown) => new
    {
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
        int from, long target, CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            if (samples.Skip(from).LastOrDefault(s => s.Index == target && s.Completed > 0) is { } frame)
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
