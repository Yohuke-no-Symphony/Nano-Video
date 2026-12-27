using System.Diagnostics;
using System.Text.Json;
using VisualMusic.Core.Projects;
using VisualMusic.Media;

namespace VisualMusic.Export.Tests;

internal static class ExportTools
{
    internal static Task EncodeAsync(string audio, string destination, double duration, VideoExportOptions? options = null,
        IProgress<double>? progress = null, Action<long>? onFrame = null, FrameRate? frameRate = null)
    {
        var video = new ProjectDocument("编码验收", 320, 180, frameRate ?? new(60));
        var buffer = new byte[video.Width * video.Height * 4];
        return FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), destination, audio, video, duration, (frame, _) =>
        {
            onFrame?.Invoke(frame.FrameIndex);
            return Task.FromResult<ReadOnlyMemory<byte>>(buffer);
        }, progress, options: (options ?? new()) with { FfprobePath = MediaTools.Resolve("ffprobe") });
    }

    internal static async Task<JsonDocument> ProbeAsync(string path) =>
        JsonDocument.Parse(await RunAsync("ffprobe", "-v", "error", "-show_streams", "-show_chapters", "-of", "json", path));

    internal static async Task<string> RunAsync(string executable, params string[] args)
    {
        var start = new ProcessStartInfo(MediaTools.Resolve(executable))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await errors);
        return await output;
    }
}
