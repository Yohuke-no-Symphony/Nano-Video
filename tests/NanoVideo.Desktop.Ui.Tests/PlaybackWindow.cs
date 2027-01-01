namespace NanoVideo.Desktop.Ui.Tests;

internal static class PlaybackWindow
{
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
