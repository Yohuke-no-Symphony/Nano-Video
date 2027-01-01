using System.Diagnostics;
using NanoVideo.Media;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

internal static class InspectorFixtures
{
    internal static void WriteFont(string path)
    {
        using var stream = SKTypeface.Default.OpenStream(out _);
        using var data = SKData.Create(stream);
        File.WriteAllBytes(path, data.ToArray());
    }

    internal static Task MakeVideo(string path, bool audio) =>
        MakeVideo(path, audio, TestContext.Current.CancellationToken);

    internal static async Task MakeVideo(string path, bool audio, CancellationToken token)
    {
        var start = new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList =
            {
                "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i",
                $"testsrc=size=128x72:rate=10:duration={(audio ? 3 : 1)}"
            }
        };
        if (audio)
        {
            foreach (var arg in new[] { "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo:d=3", "-c:a", "pcm_s16le" })
            {
                start.ArgumentList.Add(arg);
            }
        }
        start.ArgumentList.Add("-c:v");
        start.ArgumentList.Add("ffv1");
        start.ArgumentList.Add(path);
        using var process = Process.Start(start)!;
        await process.WaitForExitAsync(token);
        Assert.Equal(0, process.ExitCode);
    }
}
