using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private static async Task WaitForUnprofiledPreviewAsync(StudioController studio, PlaybackViewModel model,
        CancellationToken token)
    {
        var start = Stopwatch.GetTimestamp();
        while (studio.PreparingPreview)
        {
            if (model.CanRetryPreview || Stopwatch.GetElapsedTime(start) > TimeSpan.FromMinutes(2))
            {
                throw new InvalidOperationException($"Preview preparation stalled. {model.Status}");
            }
            await Task.Delay(10, token);
        }
        // Match the profiled run's settling interval. This path cannot certify frame completion.
        await Task.Delay(80, token);
        if (model.CanRetryPreview)
        {
            throw new InvalidOperationException($"Unprofiled preview failed. {model.Status}");
        }
    }

    private static async Task MeasureInputPauseAsync(StudioController studio, PlaybackViewModel model, ProjectFile project,
        List<PreviewSample> samples, int rounds, bool profile, string? evidence, CancellationToken token)
    {
        var queue = new List<double>();
        var handler = new List<double>();
        var stoppedTimes = new List<double>();
        var exact = new List<double>();
        var trace = new List<string>();
        for (var round = 0; round < rounds; round++)
        {
            samples.Clear();
            model.Seek(0);
            if (profile)
            {
                await WaitForScrubFrameAsync(model, samples, 0, 0, token);
            }
            else
            {
                await WaitForUnprofiledPreviewAsync(studio, model, token);
            }
            var start = Stopwatch.GetTimestamp();
            model.Toggle();
            // Require an advancing playback clock so we do not measure cancellation of startup.
            while (model.Position < .1)
            {
                if (!model.Playing || Stopwatch.GetElapsedTime(start) > TimeSpan.FromSeconds(30))
                {
                    throw new InvalidOperationException($"Playback did not advance before pause. {model.Status}");
                }
                await Task.Delay(10, token);
            }
            var from = 0;
            var posted = 0L;
            var started = 0L;
            var returned = 0L;
            await Task.Run(async () =>
            {
                posted = Stopwatch.GetTimestamp();
                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    started = Stopwatch.GetTimestamp();
                    from = samples.Count;
                    if (!model.Playing)
                    {
                        throw new InvalidOperationException("Playback ended before pause.");
                    }
                    model.Toggle();
                    returned = Stopwatch.GetTimestamp();
                }, DispatcherPriority.Input, token);
            }, token);
            await studio.PauseCompletion.WaitAsync(token);
            stoppedTimes.Add(Milliseconds(posted, Stopwatch.GetTimestamp()));
            var stopped = model.Position;
            var frame = project.Document.FrameRate.FrameAt(stopped, project.Document.Range.Start, model.Range.Duration);
            queue.Add(Milliseconds(posted, started));
            handler.Add(Milliseconds(started, returned));
            if (profile)
            {
                // The producer may drain older playback samples during the pause command.
                var last = await WaitForScrubFrameAsync(model, samples, from, frame, token, requireExact: true);
                if (!FullDetail(last))
                {
                    throw new InvalidOperationException("The pause frame lost detail.");
                }
                exact.Add(Milliseconds(posted, last.Completed));
                await Task.Delay(80, token);
                if (samples.MaxBy(s => s.Completed) != last)
                {
                    throw new InvalidOperationException("A stale frame replaced the pause frame.");
                }
            }
            else
            {
                await WaitForUnprofiledPreviewAsync(studio, model, token);
            }
            if (model.Playing || model.Position != stopped || model.PreviewDivisor != 1 || model.ShowingSimplified)
            {
                throw new InvalidOperationException("The pause position or quality changed.");
            }
            if (evidence is not null)
            {
                double? latency = profile ? exact[^1] : null;
                trace.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{round + 1},{stopped.TotalSeconds:R},{frame},{queue[^1]},{handler[^1]},{stoppedTimes[^1]},{latency}"));
            }
        }
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            phase = "pause-summary", profile, rounds, inputQueueMs = Distribution(queue),
            pauseHandlerMs = Distribution(handler), pauseSettledMs = Distribution(stoppedTimes), pauseToExactDrawMs = Distribution(exact),
            scope = "Posted transport toggle during active playback. Exact preview draws require frame profiling."
        }));
        if (evidence is not null)
        {
            File.WriteAllLines(evidence + ".pause.csv", trace.Prepend(
                "round,positionSeconds,sourceFrame,inputQueueMs,pauseHandlerMs,pauseSettledMs,pauseToExactDrawMs"));
        }
    }
}
