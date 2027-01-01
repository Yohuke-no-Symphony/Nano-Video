using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;

namespace NanoVideo.Export.Tests;

internal static class PublishedExample
{
    internal static async Task VerifyAsync(DirectoryInfo root, string executable, ProjectFile file, bool scripted, bool pinned)
    {
        Assert.True(Path.IsPathFullyQualified(executable) && File.Exists(executable), executable);
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(10));
        var token = deadline.Token;
        var directory = root.CreateSubdirectory("发布验收 24s");
        var original = file.Document;
        var input = ProjectStore.Persist(file with { Document = original with { Export = new(EncodeMode: HardwareMode.Cpu) } });
        var path = Path.Combine(file.DirectoryPath, input.Document.Timelines.Single(t => t.Id == original.TimelineId).Path);
        var movie = Path.Combine(directory.FullName, "发布包.mp4");
        var control = Path.Combine(directory.FullName, "工作进程.mp4");
        var version = pinned ? (await new ProjectVersions(input).SaveAsync("Portrait", token: token)).Id : null;
        if (scripted)
        {
            await Run(false);
            Assert.False(File.Exists(movie));
        }
        await Run(scripted);
        using var probe = JsonDocument.Parse(await ExportTools.RunAsync("ffprobe", "-v", "error", "-count_frames",
            "-show_streams", "-show_chapters", "-show_format", "-of", "json", movie));
        var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video = streams.Single(s => s.GetProperty("codec_type").GetString() == "video");
        var audio = streams.Single(s => s.GetProperty("codec_type").GetString() == "audio");
        Assert.Equal("h264", video.GetProperty("codec_name").GetString());
        Assert.Equal("720", video.GetProperty("nb_read_frames").GetString());
        Assert.Equal("30/1", video.GetProperty("avg_frame_rate").GetString());
        Assert.Equal(pinned ? (1080, 1920) : (1920, 1080),
            (video.GetProperty("width").GetInt32(), video.GetProperty("height").GetInt32()));
        Assert.Equal(24, Number(video, "duration"), 5);
        Assert.Equal("aac", audio.GetProperty("codec_name").GetString());
        Assert.Equal("48000", audio.GetProperty("sample_rate").GetString());
        Assert.Equal(24, Number(audio, "duration"), 3);
        var chapters = probe.RootElement.GetProperty("chapters").EnumerateArray().ToArray();
        var markers = original.Sequence.Markers.Where(m => m.Kind == MarkerKind.Chapter).OrderBy(m => m.Start).ToArray();
        Assert.Equal(12, chapters.Length);
        Assert.Equal(markers.Length, chapters.Length);
        for (var i = 0; i < chapters.Length; i++)
        {
            Assert.Equal(markers[i].Name, chapters[i].GetProperty("tags").GetProperty("title").GetString());
            Assert.Equal(markers[i].Start, Number(chapters[i], "start_time"), 4);
            Assert.Equal(i + 1 < markers.Length ? markers[i + 1].Start : 24, Number(chapters[i], "end_time"), 4);
        }
        await VideoExport.RunAsync(input, control, token, trusted: scripted, versionId: version);
        var digest = await Decode(movie);
        var streamsWithHash = digest.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => !line.StartsWith('#')).ToArray();
        Assert.Equal(2, streamsWithHash.Length);
        Assert.All(streamsWithHash, line => Assert.Matches("[a-fA-F0-9]{64}$", line.TrimEnd()));
        Assert.Equal(await Decode(control), digest);
        Assert.Empty(directory.EnumerateDirectories(".nanovideo-*"));

        static double Number(JsonElement item, string name) =>
            double.Parse(item.GetProperty(name).GetString()!, CultureInfo.InvariantCulture);

        static Task<string> Decode(string output) => ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", output,
            "-map", "0:v:0", "-map", "0:a:0", "-f", "streamhash", "-hash", "sha256", "-");

        async Task Run(bool trusted)
        {
            var start = new ProcessStartInfo(executable)
            {
                WorkingDirectory = directory.FullName,
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true
            };
            start.Environment["NANOVIDEO_PREFERENCES_DIRECTORY"] = root.CreateSubdirectory("Settings").FullName;
            start.ArgumentList.Add("--export");
            start.ArgumentList.Add(path);
            start.ArgumentList.Add(movie);
            if (trusted)
            {
                start.ArgumentList.Add("--trust-code");
            }
            if (version is not null)
            {
                start.ArgumentList.Add("--version");
                start.ArgumentList.Add(version);
            }
            using var process = Process.Start(start)!;
            var progress = process.StandardOutput.ReadToEndAsync(token);
            var errors = process.StandardError.ReadToEndAsync(token);
            try
            {
                await process.WaitForExitAsync(token);
                var log = await progress + await errors;
                Assert.True(process.ExitCode == (scripted && !trusted ? 1 : 0), log);
            }
            finally
            {
                if (!process.HasExited)
                {
                    process.Kill(true);
                    await process.WaitForExitAsync();
                }
            }
        }
    }
}
