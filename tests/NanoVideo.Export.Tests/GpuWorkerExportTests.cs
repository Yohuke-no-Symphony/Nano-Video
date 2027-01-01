using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Media;
using Xunit.Abstractions;

namespace NanoVideo.Export.Tests;

// The worker inherits its diagnostic directory and pipeline mode from the test host.
[Collection(nameof(ExportLocalizationCollection))]
public sealed class GpuWorkerExportTests(ITestOutputHelper output)
{
    private const string PROFILE = "NANOVIDEO_EXPORT_PROFILE";
    private const string PIPELINE = "NANOVIDEO_GPU_PIPELINE";
    private const int FRAMES = 60;

    [GpuWorkerTheory]
    [InlineData(1920, 1080, false)]
    [InlineData(1920, 1080, true)]
    [InlineData(3840, 2160, false)]
    [InlineData(3840, 2160, true)]
    public async Task HardwareVideoAndTextRemainOnGpuThroughWorker(int width, int height, bool hevc)
    {
        var backend = Environment.GetEnvironmentVariable(GpuWorkerTheoryAttribute.BACKEND)!;
        Assert.Contains(backend, OperatingSystem.IsMacOS() ? ["videotoolbox"] : new[] { "qsv", "nvenc", "amf", "intel_mf" });
        var codec = hevc ? "hevc" : "h264";
        var name = $"{codec}-{width}x{height}-60";
        var destination = Environment.GetEnvironmentVariable("NANOVIDEO_GPU_TEST_DIRECTORY");
        var root = string.IsNullOrWhiteSpace(destination)
            ? Directory.CreateTempSubdirectory("nv-gpu-worker-")
            : Directory.CreateDirectory(Path.Combine(Path.GetFullPath(destination), name));
        var previousPipeline = Environment.GetEnvironmentVariable(PIPELINE);
        var previousProfile = Environment.GetEnvironmentVariable(PROFILE);
        try
        {
            var profile = root.CreateSubdirectory("profile");
            Environment.SetEnvironmentVariable(PIPELINE, "1");
            Environment.SetEnvironmentVariable(PROFILE, profile.FullName);
            var project = await CreateAsync(root, width, height, hevc, backend == "intel_mf");
            var target = Path.Combine(root.FullName, "output.mp4");
            var events = new List<ExportEvent>();
            var settings = VideoExportSettings.From(project.Document) with { Audio = AudioExportMode.None };
            await VideoExport.RunAsync(project, target, default, diagnostic: events.Add, outputSettings: settings);
            var expected = $"{codec}_{(backend == "intel_mf" ? "mf" : backend)}";
            var decoder = Assert.Single(events, item => item.Kind == ExportEventKind.Decoder);
            Assert.Equal(OperatingSystem.IsMacOS() ? "VideoToolbox" : "D3D11VA", decoder.Backend);
            Assert.Equal(expected, Assert.Single(events, item => item.Kind == ExportEventKind.Encoder).Backend);

            var path = Assert.Single(profile.GetFiles("export-*.json")).FullName;
            var json = await File.ReadAllTextAsync(path);
            output.WriteLine($"{name} {json}");
            using var stats = JsonDocument.Parse(json);
            var report = stats.RootElement;
            Assert.Equal(expected, report.GetProperty("encoder").GetString());
            var firstPacket = report.GetProperty("firstPacketMs").GetDouble();
            Assert.InRange(firstPacket, 0, report.GetProperty("totalMs").GetDouble());
            Assert.InRange(report.GetProperty("firstFrameSubmittedMs").GetDouble(), 0, firstPacket);
            Assert.False(string.IsNullOrWhiteSpace(report.GetProperty("gpuAdapter").GetString()));
            Assert.True(string.IsNullOrEmpty(report.GetProperty("gpuFallbackReason").GetString()), json);
            Assert.Equal(FRAMES, report.GetProperty("writtenFrames").GetInt64());
            var median = report.GetProperty("writeIntervalP50Ms").GetDouble();
            Assert.True(median > 0 && report.GetProperty("writeIntervalP95Ms").GetDouble() >= median, json);
            Assert.Equal(FRAMES, report.GetProperty("gpuFrames").GetInt64());
            Assert.True(report.GetProperty("gpuVideoFrames").GetInt64() >= FRAMES, json);
            Assert.Equal(0, report.GetProperty("cpuVideoFrames").GetInt64());
            Assert.Equal(0, report.GetProperty("uploadedBytes").GetInt64());
            Assert.Equal(0, report.GetProperty("readbackBytes").GetInt64());
            await VerifyAsync(target, width, height, codec);
        }
        finally
        {
            Environment.SetEnvironmentVariable(PROFILE, previousProfile);
            Environment.SetEnvironmentVariable(PIPELINE, previousPipeline);
            if (string.IsNullOrWhiteSpace(destination))
            {
                root.Delete(true);
            }
        }
    }

    private static async Task<ProjectFile> CreateAsync(DirectoryInfo root, int width, int height, bool hevc, bool intelMf)
    {
        var source = Path.Combine(root.FullName, "input.mp4");
        var pattern = $"color=red:size={width}x{height}:rate=60:duration=1,drawbox=color=blue:t=fill:enable='gte(t,0.5)'";
        string[] options = hevc ? ["-x265-params", "pools=none:frame-threads=4:log-level=error"] : [];
        await ExportTools.RunAsync("ffmpeg", ["-v", "error", "-nostdin", "-f", "lavfi", "-i", pattern,
            "-c:v", hevc ? "libx265" : "libx264", "-preset", "ultrafast", "-threads", "4", "-bf", "0",
            "-g", "30", "-pix_fmt", "yuv420p", "-colorspace", "bt709", "-color_primaries", "bt709",
            "-color_trc", "bt709", "-color_range", "tv", .. options, source]);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, source);
        var clip = new Clip(Guid.NewGuid(), "Video", ClipKind.Video, 0, 1) { AssetId = asset.Id, IncludeAudio = false };
        var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1)
        {
            Text = new("NanoVideo 60") { FontAssetId = DefaultFonts.SansId, FontSize = height / 9 },
            Box = new(width, height)
        };
        var document = new ProjectDocument("Hardware", width, height, new(60))
        {
            Assets = [asset],
            Sequence = new()
            {
                Tracks =
                [
                    new(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [title] },
                    new(Guid.NewGuid(), "Video", TrackKind.Standard) { Clips = [clip] }
                ]
            },
            Export = new(Hevc: hevc, EncodeMode: intelMf ? HardwareMode.Auto : HardwareMode.Gpu, DecodeMode: HardwareMode.Gpu)
        };
        return ProjectStore.Open(FixtureMedia.Create(root.FullName, document).Path);
    }

    private static async Task VerifyAsync(string path, int width, int height, string codec)
    {
        using var probe = await ExportTools.ProbeAsync(path);
        var stream = Assert.Single(probe.RootElement.GetProperty("streams").EnumerateArray());
        Assert.Equal(codec, stream.GetProperty("codec_name").GetString());
        Assert.Equal(width, stream.GetProperty("width").GetInt32());
        Assert.Equal(height, stream.GetProperty("height").GetInt32());
        Assert.Equal("60/1", stream.GetProperty("avg_frame_rate").GetString());
        Assert.Equal("60", stream.GetProperty("nb_frames").GetString());
        Assert.Equal("bt709", stream.GetProperty("color_space").GetString());
        Assert.Equal("tv", stream.GetProperty("color_range").GetString());

        // Only the independent verifier performs a CPU decode.
        using var movie = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
        foreach (var red in new[] { true, false })
        {
            var frame = await movie.GetFrameAsync(red ? .2 : .8);
            var pixels = frame.Bgra;
            var white = 0;
            var background = 0;
            for (var i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i] > 210 && pixels[i + 1] > 210 && pixels[i + 2] > 210)
                {
                    ++white;
                }
                if (pixels[i + (red ? 2 : 0)] > 200 && pixels[i + (red ? 0 : 2)] < 60 && pixels[i + 1] < 60)
                {
                    ++background;
                }
            }
            Assert.True(white > width * height / 1000, "Missing white text overlay");
            Assert.True(background > width * height * .8, "Incorrect video frame or color channels");
        }
    }
}
