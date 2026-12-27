using System.Diagnostics;
using System.Text.Json;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Graph;
using VisualMusic.Media;
using VisualMusic.Media.Tests;

namespace VisualMusic.Export.Tests;

public sealed class AudioOnlyExportTests
{
    [Fact]
    public async Task ReopenedProjectRendersSynchronizedAudioAndVideo()
    {
        var full = Environment.GetEnvironmentVariable("VISUAL_MUSIC_TEST_1080P") == "1";
        using var fixture = new AudioFixture(full ? 10 : 1);
        var project = new ProjectDocument("画面", full ? 1920 : 320, full ? 1080 : 180, new(60))
        {
            Graph = NodeCatalog.Default()
        };
        var file = AssetCatalog.Import(ProjectCreationService.Create(fixture.DirectoryPath, project), fixture.Path);
        ProjectStore.Save(file);
        var reopened = ProjectStore.Open(file.Path);
        var destination = Path.Combine(fixture.DirectoryPath, "导出.mp4");
        await VideoExport.RunAsync(reopened, destination, default);
        var result = await RunAsync("ffprobe", "-v", "error", "-show_streams", "-of", "json", destination);
        using var json = JsonDocument.Parse(result);
        var streams = json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        Assert.Equal(2, streams.Length);
        Assert.Equal("audio", streams[1].GetProperty("codec_type").GetString());
        var video = streams[0];
        Assert.Equal(project.Width, video.GetProperty("width").GetInt32());
        Assert.Equal(project.Height, video.GetProperty("height").GetInt32());
        Assert.Equal("60/1", video.GetProperty("avg_frame_rate").GetString());
        Assert.Equal(full ? "600" : "60", video.GetProperty("nb_frames").GetString());
        var pts = await RunAsync("ffprobe", "-v", "error", "-select_streams", "v", "-show_entries",
            "frame=best_effort_timestamp_time", "-of", "csv=p=0", destination);
        var times = pts.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => double.Parse(s.Split(',')[0], System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.Equal(full ? 600 : 60, times.Length);
        for (var i = 0; i < times.Length; i++)
        {
            Assert.InRange(Math.Abs(times[i] - i / 60d), 0, .000001);
        }
        await RunAsync("ffmpeg", "-v", "error", "-xerror", "-i", destination, "-f", "null", "-");
    }

    [Fact]
    public async Task CancellationPreservesDestinationAndRemovesPartialFiles()
    {
        using var fixture = new AudioFixture();
        var destination = Path.Combine(fixture.DirectoryPath, "previous.mp4");
        await File.WriteAllTextAsync(destination, "previous");
        using var cancellation = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), destination, fixture.Path,
                new("取消", 320, 180, new(60)), 2, (_, token) =>
                {
                    cancellation.Cancel();
                    token.ThrowIfCancellationRequested();
                    return Task.FromResult(ReadOnlyMemory<byte>.Empty);
                }, token: cancellation.Token, options: new(Overwrite: true)));
        Assert.Equal("previous", await File.ReadAllTextAsync(destination));
        Assert.Single(Directory.EnumerateFiles(fixture.DirectoryPath, "*.mp4"));
    }

    private static async Task<string> RunAsync(string tool, params string[] args)
    {
        var start = new ProcessStartInfo(MediaTools.Resolve(tool))
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await error);
        return await output;
    }
}
