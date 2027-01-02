using System.Diagnostics;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private static async Task MeasureSeeksAsync(PlaybackViewModel model, ProjectFile project, List<PreviewSample> samples,
        long end, int rounds, bool waitForGpu, CancellationToken token)
    {
        var pipeline = model.Editor.Pipeline ?? throw new InvalidOperationException("No active pipeline.");
        var rate = project.Document.FrameRate;
        var perSecond = (double)rate.Numerator / rate.Denominator;
        if (end < 3)
        {
            throw new ArgumentOutOfRangeException(nameof(end), "Independent seeks require at least three frames.");
        }
        // Start with only the initial preview loaded. A round trip prevents same-frame presentation reuse.
        // Probe just before each second boundary as well as unrelated, reproducible random landings.
        var last = end - Math.Clamp((long)Math.Round(perSecond / 20), 1, end - 1);
        await LandAsync("cold", last);
        await LandAsync("offset", end);
        await LandAsync("repeat", last);
        await LandAsync("offset", end);
        for (var step = 0; step < rounds; step++)
        {
            var target = last - (long)Math.Round(step * Math.Max(1, perSecond));
            if (target <= 0)
            {
                break;
            }
            await LandAsync("reverse", target);
        }
        var random = new Random(0);
        for (var step = 0; step < rounds; step++)
        {
            var target = random.NextInt64(1, end);
            if (target == samples[^1].Index)
            {
                target++;
            }
            await LandAsync("random", target);
        }

        async Task LandAsync(string mode, long target)
        {
            var landing = Math.Min((target + .5) / perSecond, model.Range.Duration);
            var workers = pipeline.ComponentWorkerStarts;
            var activity = pipeline.VideoActivity;
            samples.Clear();
            var started = Stopwatch.GetTimestamp();
            model.BeginScrub();
            model.Seek(landing);
            var released = Stopwatch.GetTimestamp();
            model.EndScrub();
            var frame = await WaitForScrubFrameAsync(model, samples, 0, target, token, requireExact: true);
            if (model.Position != landing || model.Playing || !FullDetail(frame) ||
                !ReferenceEquals(pipeline, model.Editor.Pipeline) || pipeline.ComponentWorkerStarts != workers ||
                samples.MaxBy(s => s.Completed) != frame)
            {
                throw new InvalidOperationException($"Seek {mode} failed to settle at frame {target}.");
            }
            Console.WriteLine(JsonSerializer.Serialize(new
            {
                phase = "seek-case", mode, target, landing, waitForGpu, frame.Generation,
                inputToDrawMs = Milliseconds(started, frame.Completed),
                releaseMs = Math.Max(0, Milliseconds(released, frame.Completed)),
                releaseTiming = ReleaseTiming(frame, released),
                videoConversions = pipeline.VideoActivity.Conversions - activity.Conversions,
                randomSeeks = pipeline.VideoActivity.Seeks - activity.Seeks,
                canceledReads = pipeline.VideoActivity.Canceled - activity.Canceled,
                neighborHits = pipeline.VideoActivity.Hits - activity.Hits,
                transfers = SummarizeTransfers([frame])
            }));
        }
    }
}
