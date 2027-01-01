using NanoVideo.Desktop.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class PlaybackWindow
{
    // Background samples may reach the UI after it captured the input boundary. The new
    // generation always begins with a UI request, even when the old GPU queue is still draining.
    internal static PreviewSample FirstRequest(IReadOnlyList<PreviewSample> frames, int offset)
    {
        for (var index = offset; index < frames.Count; index++)
        {
            if (!frames[index].Background)
            {
                return frames[index];
            }
        }
        throw new InvalidOperationException($"No UI request at or after input boundary {offset}.");
    }

    internal static PreviewSample[] Segment(IReadOnlyList<PreviewSample> frames, int from, int to)
    {
        var start = FirstRequest(frames, from);
        var end = FirstRequest(frames, to);
        if (start.Session != end.Session || start.Generation >= end.Generation)
        {
            throw new InvalidOperationException("A playback control did not start a new preview generation.");
        }
        return frames.Where(frame => frame.Session == start.Session &&
            frame.Generation >= start.Generation && frame.Generation < end.Generation)
            .OrderBy(frame => frame.Requested).ToArray();
    }

    internal static IEnumerable<(string Phase, int Seconds, bool Report)> Runs(int seconds, bool coldOnly, bool warmOnly)
    {
        yield return ("cold", coldOnly ? seconds : Math.Min(seconds, 30), !warmOnly);
        if (!coldOnly)
        {
            yield return ("warm", seconds, true);
        }
    }

    internal static long LongestMiss(long first, long end, IEnumerable<long> onTime)
    {
        var next = first;
        var longest = 0L;
        foreach (var slot in onTime)
        {
            if (slot < next || slot >= end)
            {
                continue;
            }
            longest = Math.Max(longest, slot - next);
            next = slot + 1;
        }
        return Math.Max(longest, end - next);
    }

    internal static string Status(long slot, int fps, double audioSeconds)
    {
        // Subtracting the start before converting to milliseconds can round across the next boundary.
        return audioSeconds < slot / (double)fps ? "early" :
            audioSeconds >= (slot + 1) / (double)fps ? "late" : "on-time";
    }

    internal static bool IsLongGap(double milliseconds, int fps) => milliseconds > 1500d / fps;

    // The first second is warmup. A transport jump must not count as a real-time run.
    internal static bool CompletedRun(int seconds, double elapsed, double position) =>
        elapsed >= seconds && position >= 1 + seconds;
}
