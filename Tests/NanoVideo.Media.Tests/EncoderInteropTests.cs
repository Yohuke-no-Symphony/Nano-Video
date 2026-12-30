using System.Diagnostics;
using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media.Tests;

public sealed class EncoderInteropTests
{
    private const int WIDTH = 128;
    private const int HEIGHT = 72;
    private const int FRAME_COUNT = 30;

    [Theory]
    [InlineData(0, 0, ".mp4", "h264", "aac", "avc1")]
    [InlineData(1, 1, ".mkv", "hevc", "aac", "")]
    [InlineData(2, 2, ".webm", "vp8", "opus", "")]
    [InlineData(3, 0, ".mp4", "vp9", "opus", "vp09")]
    [InlineData(4, 0, ".mp4", "av1", "aac", "av01")]
    [InlineData(4, 1, ".mkv", "av1", "opus", "")]
    [InlineData(5, 3, ".mov", "prores", "pcm_s16le", "ap4h")]
    [InlineData(6, 3, ".mov", "prores", "aac", "ap4x")]
    public async Task MuxPreservesCodecsChaptersTimingAndStraightAlpha(int codec, int container, string extension,
        string expectedCodec, string audioCodec, string tag)
    {
        using var source = new AudioFixture(1.001);
        var audio = source.Path;
        if (audioCodec != "pcm_s16le")
        {
            audio = Path.Combine(source.DirectoryPath, audioCodec == "aac" ? "源.m4a" : "源.opus");
            await RunAsync("ffmpeg", "-nostdin", "-i", source.Path, "-c:a", audioCodec == "aac" ? "aac" : "libopus", audio);
        }
        var output = Path.Combine(source.DirectoryPath, "成片" + extension);
        var alpha = expectedCodec == "prores";
        using (var encoder = VideoEncoderHandle.Open(Path.Combine(source.DirectoryPath, "video.nut"), WIDTH, HEIGHT,
            30000, 1001, codec, (int)HardwareMode.Cpu, container, alpha ? 0 : 1, 24, 1000000, 2, alpha))
        {
            encoder.AddChapter(0, 500, "一");
            encoder.AddChapter(500, 1001, "二");
            var frame = new byte[WIDTH * HEIGHT * 4];
            for (var i = 0; i < frame.Length; i += 4)
            {
                frame[i] = 48;
                frame[i + 1] = 80;
                frame[i + 2] = 160;
                frame[i + 3] = (byte)((i / 4 % WIDTH) switch { < 32 => 0, < 96 => 128, _ => 255 });
            }
            for (var i = 0; i < FRAME_COUNT; i++)
            {
                encoder.Write(frame, WIDTH * 4, i);
            }
            encoder.Complete(output, audio);
        }

        using var probe = JsonDocument.Parse(await RunAsync("ffprobe", "-show_streams", "-show_chapters",
            "-count_packets", "-of", "json", output));
        var streams = probe.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var picture = Assert.Single(streams, stream => stream.GetProperty("codec_type").GetString() == "video");
        Assert.Equal(expectedCodec, picture.GetProperty("codec_name").GetString());
        Assert.Equal("30000/1001", picture.GetProperty("avg_frame_rate").GetString());
        Assert.Equal(FRAME_COUNT.ToString(), picture.GetProperty("nb_read_packets").GetString());
        if (tag.Length != 0)
        {
            Assert.Equal(tag, picture.GetProperty("codec_tag_string").GetString());
        }
        var sound = Assert.Single(streams, stream => stream.GetProperty("codec_type").GetString() == "audio");
        Assert.Equal(audioCodec, sound.GetProperty("codec_name").GetString());
        var chapters = probe.RootElement.GetProperty("chapters");
        Assert.Equal(2, chapters.GetArrayLength());
        Assert.Equal("二", chapters[1].GetProperty("tags").GetProperty("title").GetString());
        Assert.Equal("0.500000", chapters[1].GetProperty("start_time").GetString());

        using var video = await VideoSource.OpenAsync(output, mode: HardwareMode.Cpu);
        var pixels = (await video.GetFrameAsync(0)).Bgra;
        if (alpha)
        {
            Assert.Equal(0, pixels[3]);
            Assert.InRange(pixels[64 * 4 + 3], (byte)126, (byte)130);
            Assert.Equal(255, pixels[112 * 4 + 3]);
            // The decoder converts BT.709 to sRGB. Compare matching colors across the alpha boundary.
            Assert.True(pixels[64 * 4 + 2] > 130);
            for (var channel = 0; channel < 3; channel++)
            {
                Assert.InRange(Math.Abs(pixels[64 * 4 + channel] - pixels[112 * 4 + channel]), 0, 3);
            }
        }
        else
        {
            Assert.Equal(255, pixels[3]);
        }
    }

    [Fact]
    public void RejectsIncompatibleAudioBeforeCreatingOutput()
    {
        using var source = new AudioFixture();
        using var encoder = VideoEncoderHandle.Open(Path.Combine(source.DirectoryPath, "video.nut"), WIDTH, HEIGHT,
            24, 1, 2, (int)HardwareMode.Cpu, 2, 0, 0, 0, 2, false);
        encoder.Write(new byte[WIDTH * HEIGHT * 4], WIDTH * 4, 0);
        var output = Path.Combine(source.DirectoryPath, "invalid.webm");
        Assert.Throws<InvalidDataException>(() => encoder.Complete(output, source.Path));
        Assert.False(File.Exists(output));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(0, 3)]
    [InlineData(1, 2)]
    [InlineData(1, 3)]
    public void BitrateControlSelectsTheRequestedBackend(int codec, int rateControl)
    {
        using var source = new AudioFixture();
        var strict = OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("NANOVIDEO_TEST_VIDEOTOOLBOX") == "1";
        var mode = strict ? HardwareMode.Gpu : HardwareMode.Auto;
        using var encoder = VideoEncoderHandle.Open(Path.Combine(source.DirectoryPath, "video.nut"), 320, 180,
            60, 1, codec, (int)mode, 0, rateControl, 20, 2000000, 5, false);
        if (strict)
        {
            Assert.Equal(codec == 0 ? "h264_videotoolbox" : "hevc_videotoolbox", encoder.Backend);
            Assert.Null(encoder.FallbackReason);
        }
        var pixels = new byte[320 * 180 * 4];
        for (var i = 0; i < 6; i++)
        {
            encoder.Write(pixels, 320 * 4, i);
        }
        var output = Path.Combine(source.DirectoryPath, "bitrate.mp4");
        encoder.Complete(output, null);
        Assert.True(new FileInfo(output).Length > 0);
    }

    private static async Task<string> RunAsync(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(MediaTools.Resolve(tool))
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            ArgumentList = { "-v", "error" }
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        return output;
    }
}
