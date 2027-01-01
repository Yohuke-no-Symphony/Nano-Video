using System.Buffers.Binary;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Media.Tests;

namespace NanoVideo.Export.Tests;

public sealed class NativeEncoderTests
{
    [Theory]
    [InlineData(VideoCodec.H264, "libx264", "avc1")]
    [InlineData(VideoCodec.Hevc, "libx265", "hvc1")]
    public async Task SilentGeneratedFramesUseNativeEncoderWithoutFfmpegCli(VideoCodec codec, string expected, string tag)
    {
        using var folder = new AudioFixture();
        var output = Path.Combine(folder.DirectoryPath, "无需源视频.mp4");
        var document = new ProjectDocument("Generated", 320, 180, new(24000, 1001));
        var pixels = new byte[document.Width * document.Height * 4];
        var observed = new List<(string, string?)>();
        var options = new VideoExportOptions(MediaTools.Resolve("ffprobe"), codec, HardwareMode.Cpu,
            EncoderSelected: (backend, reason) => observed.Add((backend, reason)));
        await FfmpegVideoWriter.ExportAsync(Path.Combine(folder.DirectoryPath, "absent-ffmpeg"), output,
            null, document, .5, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(pixels), options: options);
        Assert.Equal((expected, (string?)null), Assert.Single(observed));
        using var probe = await ExportTools.ProbeAsync(output);
        var stream = Assert.Single(probe.RootElement.GetProperty("streams").EnumerateArray());
        Assert.Equal(expected, stream.GetProperty("tags").GetProperty("encoder").GetString());
        Assert.Equal(tag, stream.GetProperty("codec_tag_string").GetString());
        Assert.Equal("24000/1001", stream.GetProperty("avg_frame_rate").GetString());
        Assert.Equal("12", stream.GetProperty("nb_frames").GetString());
        Assert.Equal("yuv420p", stream.GetProperty("pix_fmt").GetString());
        Assert.Equal("bt709", stream.GetProperty("color_space").GetString());
        Assert.Equal("tv", stream.GetProperty("color_range").GetString());
        var bytes = await File.ReadAllBytesAsync(output);
        var moov = bytes.AsSpan().IndexOf("moov"u8);
        Assert.True(moov >= 0 && moov < bytes.AsSpan().IndexOf("mdat"u8));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.DirectoryPath, ".nanovideo-*"));
    }

    [Fact]
    public async Task FailedFinalProbeDoesNotPublishTheTemporaryFile()
    {
        using var folder = new AudioFixture();
        var output = Path.Combine(folder.DirectoryPath, "old.mp4");
        await File.WriteAllTextAsync(output, "old");
        var pixels = new byte[128 * 72 * 4];
        var options = new VideoExportOptions(MediaTools.Resolve("ffmpeg"), EncodeMode: HardwareMode.Cpu, Overwrite: true);
        await Assert.ThrowsAsync<InvalidDataException>(() => FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"),
            output, null, new("Generated", 128, 72, new(30)), .1,
            (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(pixels), options: options));
        Assert.Equal("old", await File.ReadAllTextAsync(output));
        Assert.Empty(Directory.EnumerateFileSystemEntries(folder.DirectoryPath, ".nanovideo-*"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LateFirstMarkerKeepsExactNeroChapterTime(bool multiple)
    {
        using var folder = new AudioFixture();
        var output = Path.Combine(folder.DirectoryPath, "chapters.mp4");
        var pixels = new byte[128 * 72 * 4];
        var chapters = new List<VideoChapter> { new(.125, "Intro") };
        if (multiple)
        {
            chapters.Add(new(.75, "Part 2"));
        }
        var options = new VideoExportOptions(MediaTools.Resolve("ffprobe"), EncodeMode: HardwareMode.Cpu,
            Chapters: chapters);
        await FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), output, null, new("Chapters", 128, 72, new(24)),
            1, (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(pixels), options: options);
        var bytes = await File.ReadAllBytesAsync(output);
        var atom = bytes.AsSpan().IndexOf("chpl"u8);
        Assert.True(atom > 0);
        Assert.Equal(chapters.Count, bytes[atom + 12]);
        Assert.Equal(1250000L, BinaryPrimitives.ReadInt64BigEndian(bytes.AsSpan(atom + 13)));
    }

    [Theory]
    [InlineData(VideoCodec.H264)]
    [InlineData(VideoCodec.Hevc)]
    public async Task GpuModeNeverSubstitutesASoftwareEncoder(VideoCodec codec)
    {
        using var folder = new AudioFixture();
        var output = Path.Combine(folder.DirectoryPath, "hardware.mp4");
        var pixels = new byte[320 * 180 * 4];
        var document = new ProjectDocument("GPU", 320, 180, new(60));
        string? backend = null;
        var options = new VideoExportOptions(MediaTools.Resolve("ffprobe"), codec, HardwareMode.Gpu,
            EncoderSelected: (encoder, _) => backend = encoder);
        try
        {
            await FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), output, null, document, .1,
                (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(pixels), options: options);
        }
        catch (InvalidDataException error) when (backend == null &&
            Environment.GetEnvironmentVariable("NANOVIDEO_TEST_VIDEOTOOLBOX") != "1")
        {
            Assert.Contains("无法初始化编码器", error.Message);
            Assert.False(File.Exists(output));
            Assert.Empty(Directory.EnumerateFileSystemEntries(folder.DirectoryPath, ".nanovideo-*"));
            return;
        }
        Assert.NotNull(backend);
        Assert.Matches("^(h264|hevc)_(videotoolbox|nvenc|qsv|amf)$", backend);
        using var probe = await ExportTools.ProbeAsync(output);
        var picture = probe.RootElement.GetProperty("streams")[0];
        Assert.Equal(backend, picture.GetProperty("tags").GetProperty("encoder").GetString());
    }
}
