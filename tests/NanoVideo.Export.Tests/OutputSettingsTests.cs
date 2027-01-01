using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;

namespace NanoVideo.Export.Tests;

public sealed class OutputSettingsTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-output-");

    [Theory]
    [InlineData(VideoCodec.H264, VideoContainer.Mkv, AudioExportMode.Aac, "aac")]
    [InlineData(VideoCodec.Hevc, VideoContainer.Mkv, AudioExportMode.Opus, "opus")]
    [InlineData(VideoCodec.Vp8, VideoContainer.WebM, AudioExportMode.CopyCompatible, "opus")]
    [InlineData(VideoCodec.Vp9, VideoContainer.Mp4, AudioExportMode.Opus, "opus")]
    [InlineData(VideoCodec.Vp9, VideoContainer.WebM, AudioExportMode.Opus, "opus")]
    [InlineData(VideoCodec.Av1, VideoContainer.Mp4, AudioExportMode.None, null)]
    [InlineData(VideoCodec.Av1, VideoContainer.WebM, AudioExportMode.Opus, "opus")]
    [InlineData(VideoCodec.ProRes4444, VideoContainer.Mov, AudioExportMode.Aac, "aac")]
    public async Task WorkerExportsSelectedStreamsAndChapters(VideoCodec codec, VideoContainer container,
        AudioExportMode audio, string? expectedAudio)
    {
        var project = await CreateAsync();
        var output = Path.Combine(root.FullName, "选段" + container.Extension());
        var settings = new VideoExportSettings(new(128, 72), new(30000, 1001), new(.25, .5))
        {
            Codec = codec, Container = container, EncodeMode = HardwareMode.Cpu, Audio = audio,
            RateControl = container == VideoContainer.Mov ? VideoRateControl.Automatic : VideoRateControl.Quality
        };
        await VideoExport.RunAsync(project, output, default, outputSettings: settings);
        using var probe = await ExportTools.ProbeAsync(output);
        var video = Stream(probe, "video");
        Assert.Equal(VideoExportCapabilities.Get(codec).Name, video.GetProperty("codec_name").GetString());
        Assert.Equal("30000/1001", video.GetProperty("avg_frame_rate").GetString());
        Assert.Equal(128, video.GetProperty("width").GetInt32());
        var sound = probe.RootElement.GetProperty("streams").EnumerateArray()
            .Where(s => s.GetProperty("codec_type").GetString() == "audio").ToArray();
        if (expectedAudio == null)
        {
            Assert.Empty(sound);
        }
        else
        {
            Assert.Equal(expectedAudio, Assert.Single(sound).GetProperty("codec_name").GetString());
        }
        var chapter = Assert.Single(probe.RootElement.GetProperty("chapters").EnumerateArray());
        Assert.Equal("段落", chapter.GetProperty("tags").GetProperty("title").GetString());
    }

    [Theory]
    [InlineData(.250000333333, .6, "新章", 2)]
    [InlineData(.26, .4999999, "上章", 3)]
    public async Task WorkerClipsChaptersAtTheOutputTimebase(double first, double last, string title, int count)
    {
        var file = await CreateAsync();
        var sequence = file.Document.Sequence with
        {
            Markers =
            [
                new(Guid.NewGuid(), "序章", 0, MarkerKind.Chapter),
                new(Guid.NewGuid(), "上章", .1, MarkerKind.Chapter),
                new(Guid.NewGuid(), "新章", first, MarkerKind.Chapter),
                new(Guid.NewGuid(), "中段", .4, MarkerKind.Chapter),
                new(Guid.NewGuid(), "下章", last, MarkerKind.Chapter)
            ]
        };
        file = ProjectStore.Persist(file with { Document = file.Document with { Sequence = sequence } });
        var settings = new VideoExportSettings(new(128, 72), new(24), new(.25, .5))
        {
            EncodeMode = HardwareMode.Cpu, Audio = AudioExportMode.None
        };
        var output = Path.Combine(root.FullName, "选段.mp4");
        await VideoExport.RunAsync(file, output, default, outputSettings: settings);
        using var probe = await ExportTools.ProbeAsync(output);
        var chapters = probe.RootElement.GetProperty("chapters");
        Assert.Equal(count, chapters.GetArrayLength());
        Assert.Equal(title, chapters[0].GetProperty("tags").GetProperty("title").GetString());
        Assert.Equal("0.000000", chapters[0].GetProperty("start_time").GetString());
        var final = chapters[count - 1];
        Assert.Equal("中段", final.GetProperty("tags").GetProperty("title").GetString());
        Assert.Equal("0.150000", final.GetProperty("start_time").GetString());
        Assert.Equal("0.250000", final.GetProperty("end_time").GetString());
    }

    [Theory]
    [InlineData(VideoCodec.ProRes4444, "ap4h", false)]
    [InlineData(VideoCodec.ProRes4444Xq, "ap4x", true)]
    public async Task StraightAlphaAndMotionAreRenderedAtOutputClock(VideoCodec codec, string tag, bool retained)
    {
        var file = await CreateAsync();
        var version = retained ? (await new ProjectVersions(file).SaveAsync("透明图层")).Id : null;
        var output = Path.Combine(root.FullName, "透明.mov");
        var settings = new VideoExportSettings(new(320, 240), new(60), new(.25, .75))
        {
            Codec = codec, Container = VideoContainer.Mov, EncodeMode = HardwareMode.Cpu, Alpha = true,
            Audio = AudioExportMode.Pcm
        };
        var before = File.ReadAllBytes(file.Path);
        await VideoExport.RunAsync(file, output, default, versionId: version, outputSettings: settings);
        Assert.Equal(before, File.ReadAllBytes(file.Path));
        var reopened = ProjectStore.Open(file.Path).Document;
        Assert.Equal(new FrameRate(24), reopened.FrameRate);
        Assert.Equal(160, reopened.Width);
        Assert.Equal(file.Document.Range, reopened.Range);
        using var probe = await ExportTools.ProbeAsync(output);
        var video = Stream(probe, "video");
        Assert.Equal(tag, video.GetProperty("codec_tag_string").GetString());
        Assert.StartsWith("yuva444p", video.GetProperty("pix_fmt").GetString());
        Assert.Equal("60/1", video.GetProperty("avg_frame_rate").GetString());
        Assert.Equal("30", video.GetProperty("nb_frames").GetString());
        var audio = Stream(probe, "audio");
        Assert.Equal("pcm_s16le", audio.GetProperty("codec_name").GetString());
        Assert.Equal(24000, audio.GetProperty("duration_ts").GetInt64());
        var raw = Path.Combine(root.FullName, "frames.rgba");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", output, "-map", "0:v", "-pix_fmt", "rgba", "-f", "rawvideo", raw);
        var frames = File.ReadAllBytes(raw);
        Assert.Equal(320 * 240 * 4 * 30, frames.Length);
        var positions = new List<int>();
        for (var i = 0; i < 30; i++)
        {
            var offset = i * 320 * 240 * 4;
            Assert.InRange(frames[offset + 3], 0, 2);
            var row = offset + 320 * 120 * 4;
            var filled = Enumerable.Range(0, 320).Where(x => frames[row + x * 4 + 3] >= 64).ToArray();
            Assert.InRange(filled.Length, 62, 66);
            var middle = row + filled[filled.Length / 2] * 4;
            Assert.InRange(frames[middle], 240, 255);
            Assert.InRange(frames[middle + 3], 125, 131);
            positions.Add(filled[0]);
        }
        Assert.True(positions.Distinct().Count() > 24, string.Join(", ", positions));
        Assert.True(positions.First() < positions.Last());
    }

    [Fact]
    public async Task VideoSamplesKeepSourceTimestampsWhenTheClockChanges()
    {
        var movie = Path.Combine(root.FullName, "source.mp4");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "color=red:s=160x90:r=10:d=0.5", "-f", "lavfi", "-i", "color=blue:s=160x90:r=10:d=0.5",
            "-filter_complex", "[0:v][1:v]concat=n=2:v=1:a=0", "-c:v", "libx264", movie);
        var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Video", 160, 90, new(24)));
        project = AssetCatalog.Import(project, movie);
        var clip = new Clip(Guid.NewGuid(), "Film", ClipKind.Video, 0, 1)
        {
            AssetId = project.Document.Assets.Single().Id
        };
        var track = new Track(Guid.NewGuid(), "Source", TrackKind.Standard) { Clips = [clip] };
        var document = project.Document with { Sequence = new() { Tracks = [track] } };
        project = ProjectStore.Persist(project with { Document = document });
        var settings = new VideoExportSettings(new(160, 90), new(60), new(.25, .75))
        {
            EncodeMode = HardwareMode.Cpu, DecodeMode = HardwareMode.Cpu
        };
        var output = Path.Combine(root.FullName, "60fps.mp4");
        await VideoExport.RunAsync(project, output, default, outputSettings: settings);
        var raw = Path.Combine(root.FullName, "colors.rgb");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", output, "-vf", "scale=1:1",
            "-pix_fmt", "rgb24", "-f", "rawvideo", raw);
        var colors = File.ReadAllBytes(raw);
        Assert.Equal(30 * 3, colors.Length);
        for (var i = 0; i < 30; i++)
        {
            Assert.True(colors[3 * i + (i < 15 ? 0 : 2)] > 200, $"Frame {i}");
        }
    }

    [Fact]
    public async Task WebMCopiesEligibleOpusPacketsAndHandlesShortCuts()
    {
        var original = Path.Combine(root.FullName, "source.opus");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "anoisesrc=d=1:s=48000:seed=7",
            "-c:a", "libopus", "-b:a", "96k", original);
        var settings = new VideoExportSettings(new(320, 180), new(60), new())
        {
            Codec = VideoCodec.Vp9, Container = VideoContainer.WebM, EncodeMode = HardwareMode.Cpu
        };
        var path = Path.Combine(root.FullName, "copy.webm");
        await ExportTools.EncodeAsync(original, path, 1, new(Settings: settings));
        var hashes = await Hashes(original);
        Assert.Contains("SHA256:", hashes);
        Assert.Equal(hashes, await Hashes(path));
        await ExportTools.EncodeAsync(original, Path.Combine(root.FullName, "short.webm"), .01,
            new(Settings: settings with { Audio = AudioExportMode.Opus }));

        static Task<string> Hashes(string file) =>
            ExportTools.RunAsync("ffprobe", "-v", "error", "-select_streams", "a:0", "-show_packets",
                "-show_data_hash", "sha256", "-show_entries", "packet=data_hash:packet_side_data=",
                "-of", "csv=p=0", file);
    }

    [Fact]
    public void InvalidCombinationsAreRejectedBeforeRendering()
    {
        var settings = new VideoExportSettings(new(1280, 720), new(60), new());
        Assert.Throws<InvalidDataException>(() => (settings with { Alpha = true }).Validate());
        Assert.Throws<InvalidDataException>(() => (settings with { Container = VideoContainer.WebM }).Validate());
        Assert.Throws<InvalidDataException>(() => (settings with { Codec = VideoCodec.Vp8 }).Validate());
        Assert.Throws<InvalidDataException>(() => (settings with { Audio = AudioExportMode.Pcm }).Validate());
        Assert.Throws<InvalidDataException>(() => settings.Validate("test.mov"));
        Assert.Equal((0d, 15d, 160d, 90d), new VideoExportGeometry(160, 120).Place(320, 180));
        Assert.Equal((-40d, 0d, 320d, 180d), new VideoExportGeometry(240, 180, ExportFit.Cover).Place(320, 180));
        Assert.Equal((0d, 0d, 240d, 180d), new VideoExportGeometry(240, 180, ExportFit.Stretch).Place(320, 180));
    }

    private static JsonElement Stream(JsonDocument probe, string kind) => probe.RootElement.GetProperty("streams")
        .EnumerateArray().Single(s => s.GetProperty("codec_type").GetString() == kind);

    private async Task<ProjectFile> CreateAsync()
    {
        var wave = Path.Combine(root.FullName, "测试.wav");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=48000:d=1", wave);
        var layer = new Clip(Guid.NewGuid(), "色块", ClipKind.Shape, 0, 1)
        {
            Shape = new() { Fill = 0x80FF4030 }, Box = new(32, 40),
            Curves = [new("Position", [new(0, new Vector2(-54, 0)), new(1, new Vector2(54, 0))])]
        };
        var file = ProjectCreationService.Create(root.FullName, new ProjectDocument("导出", 160, 90, new(24))
        {
            Sequence = new()
            {
                Tracks = [new(Guid.NewGuid(), "轨道", TrackKind.Standard) { Clips = [layer] }],
                Markers = [new(Guid.NewGuid(), "段落", .25, MarkerKind.Chapter)]
            }
        });
        return ExportTools.AddAudioClip(file, wave, 1);
    }

    public void Dispose() => root.Delete(true);
}
