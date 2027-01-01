namespace NanoVideo.Desktop.Ui.Tests;

internal static class PlaybackWindow
{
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
