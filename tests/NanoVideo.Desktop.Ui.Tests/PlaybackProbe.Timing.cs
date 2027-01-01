using NanoVideo.Desktop.Rendering;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

internal static partial class PlaybackProbe
{
    private static string? WindowsComposition =>
        Environment.GetEnvironmentVariable("NANOVIDEO_TEST_WIN32_COMPOSITION");

    private static double? Elapsed(long start, long end) =>
        start > 0 && end >= start ? Milliseconds(start, end) : null;

    private static object SummarizePeriod(PreviewSample[] requests, int cadence, int start, int seconds, long playing)
    {
        var first = start * (long)cadence;
        var end = first + seconds * cadence;
        var slots = requests.Where(s => s.Slot >= first && s.Slot < end).ToArray();
        var rendered = slots.Where(s => s.Completed > 0).OrderBy(s => s.Completed).DistinctBy(s => s.Slot).ToArray();
        var onTime = rendered.Where(s => WindowStatus(s, cadence) == "on-time").Select(s => s.Slot).Order().ToArray();
        var previous = requests.Where(s => s.Slot < first && s.Completed > 0).MaxBy(s => s.Completed);
        double? maxGapMs = null;
        long? gapEndingAtSlot = null;
        foreach (var current in rendered)
        {
            if (previous is not null && Milliseconds(previous.Completed, current.Completed) is var gap && gap > (maxGapMs ?? -1))
            {
                maxGapMs = gap;
                gapEndingAtSlot = current.Slot;
            }
            previous = current;
        }
        return new
        {
            startSeconds = start,
            seconds,
            expected = cadence * seconds,
            attempts = slots.Length,
            drawn = rendered.Length,
            onTime = onTime.Length,
            firstDrawMs = Elapsed(playing, rendered.FirstOrDefault()?.Completed ?? 0),
            mostConsecutiveMisses = PlaybackWindow.LongestMiss(first, end, onTime),
            maxGapMs,
            gapEndingAtSlot
        };
    }

    private static object SummarizeTiming(PreviewSample[] requests, int cadence, int seconds)
    {
        // Multiple requests can represent a single display slot after recovery. Count each slot
        // once by the furthest point it reached, but measure the cost of every worker execution.
        var slots = requests.GroupBy(s => s.Slot)
            .Select(group => group.MaxBy(s => s.Completed > 0 ? 4 :
                s.Submitted > 0 ? 3 : s.Prepared > 0 ? 2 : s.Started > 0 ? 1 : 0)!).ToArray();
        var workers = requests.Where(s => s.WorkerStarted > 0).ToArray();
        var intervals = workers.Zip(workers.Skip(1)).Where(pair =>
            pair.First.Generation == pair.Second.Generation && pair.First.GpuReady > 0).ToArray();
        var submitted = slots.Where(s => s.Submitted > 0).ToArray();
        var rendered = submitted.Where(s => s.Completed > 0).ToArray();
        var late = rendered.Where(s => WindowStatus(s, cadence) == "late").ToArray();
        bool Expired(PreviewSample sample) => sample.SubmittedAtSeconds >= (sample.Slot + 1) / (double)cadence;

        return new
        {
            requestedWin32Composition = OperatingSystem.IsWindows() ? WindowsComposition ?? "default" : null,
            inFlightLimit = GpuRenderSession.MaxPendingFrames,
            backgroundRequests = requests.Count(s => s.Background),
            completionSignals = requests.Count(s => s.UsesCompletionSignal),
            synchronousGpuFrames = requests.Count(s => !s.UsesCompletionSignal && s.GpuReady > 0),
            notRequested = cadence * seconds - slots.Length,
            replacedBeforeStart = slots.Count(s => s.Started == 0),
            startedWithoutResult = slots.Count(s => s.Started > 0 && s.Prepared == 0 && s.Submitted == 0),
            preparedWithoutSubmission = slots.Count(s => s.Prepared > 0 && s.Submitted == 0),
            submittedUndrawn = submitted.Length - rendered.Length,
            lateAtSubmission = late.Count(Expired),
            lateAfterSubmission = late.Count(s => !Expired(s)),
            evaluablePairs = intervals.Length,
            overlapped = intervals.Count(pair => pair.Second.WorkerStarted < pair.First.GpuReady),
            queueMs = Distribution(requests.Where(s => s.Started > 0).Select(s => Milliseconds(s.Requested, s.Started))),
            workerQueueMs = Distribution(workers.Select(s => Milliseconds(s.Started, s.WorkerStarted))),
            workerMs = Distribution(workers.Where(s => s.Prepared > 0).Select(s => Milliseconds(s.WorkerStarted, s.Prepared))),
            workerToUiMs = Distribution(workers.Where(s => s.Dispatched > 0).Select(s => Milliseconds(s.Prepared, s.Dispatched))),
            outstandingGpuMs = Distribution(workers.Where(s => s.GpuReady > 0)
                .Select(s => Math.Max(0, Milliseconds(s.Prepared, s.GpuReady)))),
            gpuReadyToSubmitMs = Distribution(submitted.Where(s => s.GpuReady > 0)
                .Select(s => Milliseconds(s.GpuReady, s.Submitted))),
            submissionLeadMs = Distribution(submitted.Where(s => s.SubmittedAtSeconds.HasValue)
                .Select(s => 1000 * (s.Slot / (double)cadence - s.SubmittedAtSeconds!.Value)))
        };
    }
}
