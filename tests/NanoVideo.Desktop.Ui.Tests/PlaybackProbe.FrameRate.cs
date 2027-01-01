using System.Diagnostics;
using System.Globalization;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private static readonly int[] PREVIEW_RATES = [0, 15, 24, 25, 30, 50, 60];

    private static bool TryReadFrameRate(string[] args, out int fps)
    {
        fps = 0;
        var options = args.Where(arg => arg.StartsWith("--fps=", StringComparison.Ordinal)).ToArray();
        return options.Length == 0 || options.Length == 1 &&
            int.TryParse(options[0].AsSpan("--fps=".Length), NumberStyles.None, CultureInfo.InvariantCulture, out fps) &&
            PREVIEW_RATES.Contains(fps);
    }

    // Compute independently of the production scheduler. At 24 fps, window 25 starts at 25/24 seconds and presents frame 62.
    private static long SourceAt(long slot, int fps) => slot * FPS / fps;
    private static long SlotOf(long source, int fps) => (source * fps + FPS - 1) / FPS;

    private static double OffsetMs(PreviewSample sample, int fps) =>
        (sample.AudioSeconds - SlotOf(sample.Index, fps) / (double)fps) * 1000;

    private static string WindowStatus(PreviewSample sample, int fps)
    {
        if (sample.Completed == 0)
        {
            return "undrawn";
        }
        return PlaybackWindow.Status(SlotOf(sample.Index, fps), fps, sample.AudioSeconds);
    }

    private static void VerifyTimeline(StudioController studio, PlaybackViewModel model, ProjectFile file,
        double duration, int fps, PreviewQuality quality)
    {
        if (model.Rate != new FrameRate(FPS) || model.Rate != file.Document.FrameRate ||
            studio.Document.FrameRate != file.Document.FrameRate || studio.Document.Range != file.Document.Range ||
            model.Range.Duration != duration || model.Quality != quality || model.PreviewFrameRate != fps)
        {
            throw new InvalidOperationException($"Changing playback to {fps} fps altered timeline or preview settings.");
        }
    }

    private static void VerifySchedule(IEnumerable<PreviewSample> samples, int fps, string phase)
    {
        foreach (var sample in samples)
        {
            if (sample.Index < 0 || SourceAt(SlotOf(sample.Index, fps), fps) != sample.Index)
            {
                throw new InvalidOperationException($"{phase}: source frame {sample.Index} is outside the {fps} fps cadence.");
            }
        }
    }

    private static async Task<object> VerifyFrameRateControlsAsync(PreviewPanel panel, StudioController studio,
        ProjectFile file, List<PreviewSample> frames, int playbackRequests, double stopped, int fps, double duration,
        PreviewQuality quality, Func<long, Action, Task<PreviewSample>> waitForFrame, CancellationToken token)
    {
        var model = (PlaybackViewModel)panel.DataContext!;
        var divisor = PausedDivisor(quality);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(90));
        var pausedFrame = await VerifyPauseAsync(playbackRequests, stopped);
        var start = Segment("start", 0, playbackRequests, fps, 0);
        // Verify paused seeks outside the timing interval. No candidate set below 60 fps contains frame 59.
        const long EXACT_FRAME = FPS - 1;
        const double EXACT_TIME = (EXACT_FRAME + .25) / FPS;
        var exact = await waitForFrame(EXACT_FRAME, () => model.Seek(EXACT_TIME));
        if (model.Playing || model.Position != EXACT_TIME || exact.Render.Simplified || !exact.Render.Exact ||
            exact.Render.OutputDivisor != divisor)
        {
            throw new InvalidOperationException("Paused seek did not show the exact timeline frame at the chosen resolution.");
        }
        VerifyTimeline(studio, model, file, duration, fps, quality);
        var resumedAt = frames.Count;
        model.Toggle();
        if (!model.Playing || model.Position != EXACT_TIME)
        {
            throw new InvalidOperationException("Playback did not resume at the source position.");
        }
        await AdvanceAsync(EXACT_TIME, fps);
        // Seek with the device clock running to bypass the ruler's pause, drag and resume sequence.
        var seekAt = frames.Count;
        model.Seek(EXACT_TIME);
        if (!model.Playing || model.Position != EXACT_TIME)
        {
            throw new InvalidOperationException("Seeking while playing stopped or quantized the source clock.");
        }
        await AdvanceAsync(EXACT_TIME, fps);
        var alternate = fps == 24 ? 30 : 24;
        var change = await ChangeAsync(alternate);
        var restore = await ChangeAsync(fps);
        var end = frames.Count;
        model.Toggle();
        await studio.PauseCompletion.WaitAsync(deadline.Token);
        var finalPosition = model.Position;
        var finalFrame = await VerifyPauseAsync(end, finalPosition);
        var expectedPlayingFrame = SourceAt((long)Math.Floor(EXACT_TIME * fps), fps);
        var resume = Segment("resume", resumedAt, seekAt, fps, expectedPlayingFrame);
        var seek = Segment("seek", seekAt, change.From, fps, expectedPlayingFrame);
        var switched = Segment("switch", change.From, restore.From, alternate);
        var restored = Segment("restore", restore.From, end, fps);

        // Seek to the end and replay in a single input cycle to avoid rebuilding the entire feedback history first.
        model.BeginScrub();
        model.Seek(duration);
        model.EndScrub();
        if (model.Position != duration || model.Playing)
        {
            throw new InvalidOperationException("The paused transport did not reach the end.");
        }
        var replayAt = frames.Count;
        model.Toggle();
        if (!model.Playing || model.Position != 0 || frames.Skip(replayAt).Count(frame => frame.Index == 0) != 1)
        {
            throw new InvalidOperationException("Restarting from the end must request source frame 0 exactly once.");
        }
        await AdvanceAsync(0, fps);
        var replayEnd = frames.Count;
        var stepFrom = SourceAt((long)Math.Floor(Math.BitIncrement(model.Position * fps)), fps);
        model.Step(1);
        var replayPosition = model.Position;
        if (model.Playing || Math.Abs(replayPosition - (stepFrom + 1d) / FPS) > 1e-9)
        {
            throw new InvalidOperationException("Stepping during playback must pause on the adjacent timeline frame.");
        }
        var replayPausedFrame = await VerifyPauseAsync(replayEnd, replayPosition);
        var replay = Segment("replay", replayAt, replayEnd, fps, 0);
        model.Toggle();
        await AdvanceAsync(replayPosition, fps);
        var rapid = model.Position;
        model.Toggle();
        model.Toggle();
        await studio.PauseCompletion.WaitAsync(deadline.Token);
        if (!model.Playing || model.Position < rapid)
        {
            throw new InvalidOperationException("Immediate resume lost the final device position.");
        }
        await AdvanceAsync(model.Position, fps);
        model.Toggle();
        const double OVERRIDE = 28.25 / FPS;
        var overrideStart = frames.Count;
        model.Seek(OVERRIDE);
        await studio.PauseCompletion.WaitAsync(deadline.Token);
        await VerifyPauseAsync(overrideStart, OVERRIDE);
        return new
        {
            start, stopped, pausedFrame, seekSeconds = EXACT_TIME, seekFrame = exact.Index,
            resume, seek, switchedAt = change.Seconds, switched, restoredAt = restore.Seconds, restored,
            finalPosition, finalFrame, replay, replayPosition, replayPausedFrame
        };

        async Task<long> VerifyPauseAsync(int from, double seconds)
        {
            var expected = file.Document.FrameRate.FrameAt(seconds, file.Document.Range.Start, duration);
            while (!frames.Skip(from).Any(frame => frame.Completed > 0 && frame.Index == expected &&
                frame.Render.Exact && frame.Render.OutputDivisor == divisor && !frame.Render.Simplified))
            {
                if (model.Playing || model.Position != seconds || !model.CanPlay)
                {
                    throw new InvalidOperationException($"Pause failed at source frame {expected}. {model.Status}");
                }
                await Task.Delay(15, deadline.Token);
            }
            await Task.Delay(80, deadline.Token);
            VerifyTimeline(studio, model, file, duration, fps, quality);
            var last = frames.Skip(from).MaxBy(frame => frame.Completed);
            if (model.Playing || model.Position != seconds || model.PreviewDivisor != divisor || model.ShowingSimplified ||
                last is null || last.Index != expected || !last.Render.Exact ||
                last.Render.OutputDivisor != divisor || last.Render.Simplified)
            {
                throw new InvalidOperationException($"Playback moved or failed to restore the requested quality after pause at {seconds:R}.");
            }
            return expected;
        }

        async Task<(int From, double Seconds)> ChangeAsync(int rate)
        {
            var from = -1;
            var seconds = 0d;
            await SelectFrameRateAsync(panel, rate, deadline.Token, beforeSelection: () =>
            {
                if (!model.Playing)
                {
                    throw new InvalidOperationException("Opening the frame rate menu stopped playback.");
                }
                from = frames.Count;
                seconds = model.Position;
            });
            var earliest = (long)Math.Floor(Math.BitIncrement(seconds * rate));
            var latest = (long)Math.Floor(Math.BitIncrement(model.Position * rate));
            var first = PlaybackWindow.FirstRequest(frames, from);
            if (first.Index < SourceAt(earliest, rate) || first.Index > SourceAt(latest, rate))
            {
                throw new InvalidOperationException($"The first {rate} fps request did not follow the live audio clock.");
            }
            await AdvanceAsync(seconds, rate);
            return (from, seconds);
        }

        async Task AdvanceAsync(double seconds, int rate)
        {
            var last = seconds;
            while (true)
            {
                if (!model.Playing || model.Position < last)
                {
                    throw new InvalidOperationException($"Playback stopped or jumped back at {rate} fps. {model.Status}");
                }
                last = model.Position;
                if (last >= seconds + .5)
                {
                    break;
                }
                await Task.Delay(20, deadline.Token);
            }
            VerifyTimeline(studio, model, file, duration, rate, quality);
        }

        object Segment(string name, int from, int to, int rate, long? first = null)
        {
            var requests = PlaybackWindow.Segment(frames, from, to);
            VerifySchedule(requests, rate, name);
            // Callbacks that finish after a seek or quality switch cannot establish that the preceding segment was presented.
            var cutoff = PlaybackWindow.FirstRequest(frames, to).Requested;
            var drawn = requests.Where(sample => sample.Completed > 0 && sample.Completed < cutoff)
                .DistinctBy(sample => sample.Index).OrderBy(sample => sample.Completed).ToArray();
            if (drawn.Length == 0 || first is not null && requests[0].Index != first)
            {
                throw new InvalidOperationException($"{name}: {rate} fps requested {requests.FirstOrDefault()?.Index}, " +
                    $"expected {first}, drawn {drawn.Length}.");
            }
            return new
            {
                generation = requests[0].Generation,
                priorNotifications = frames.Skip(from).TakeWhile(frame => frame.Background).Select(frame => frame.Index).ToArray(),
                fps = rate, firstRequest = requests[0].Index, firstDraw = drawn[0].Index, lastDraw = drawn[^1].Index,
                firstRequestShown = drawn[0].Index == requests[0].Index,
                drawn = drawn.Length, onTime = drawn.Count(sample => WindowStatus(sample, rate) == "on-time"),
                audioSeconds = drawn[^1].AudioSeconds - drawn[0].AudioSeconds,
                elapsedSeconds = Stopwatch.GetElapsedTime(drawn[0].Completed, drawn[^1].Completed).TotalSeconds
            };
        }
    }
}
