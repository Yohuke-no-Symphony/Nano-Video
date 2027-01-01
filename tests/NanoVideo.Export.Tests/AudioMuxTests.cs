using NanoVideo.Core.Projects;
using NanoVideo.Media.Tests;
using Xunit.Abstractions;

namespace NanoVideo.Export.Tests;

public sealed class AudioMuxTests(ITestOutputHelper output)
{
    [Fact]
    public async Task CopiesTheWholeAacStreamWithOriginalPrimingAndTimestamps()
    {
        using var fixture = new AudioFixture(1);
        var audio = Path.Combine(fixture.DirectoryPath, "原音轨.m4a");
        var video = Path.Combine(fixture.DirectoryPath, "封装.mp4");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", fixture.Path, "-c:a", "aac", "-b:a", "128k", audio);
        await ExportTools.EncodeAsync(audio, video, 1);
        var source = await PacketsAsync(audio);
        Assert.Contains("SHA256:", source);
        Assert.Equal(source, await PacketsAsync(video));
        using var probe = await ExportTools.ProbeAsync(video);
        Assert.Equal("60", probe.RootElement.GetProperty("streams")[0].GetProperty("nb_frames").GetString());
        Assert.Empty(probe.RootElement.GetProperty("chapters").EnumerateArray());
    }

    [Fact]
    public async Task TrimmingAacUsesTheRequestedInterval()
    {
        using var fixture = new AudioFixture(1);
        var audio = Path.Combine(fixture.DirectoryPath, "完整.m4a");
        var video = Path.Combine(fixture.DirectoryPath, "片段.mp4");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", fixture.Path, "-c:a", "aac", audio);
        await ExportTools.EncodeAsync(audio, video, 0.5);
        using var probe = await ExportTools.ProbeAsync(video);
        var streams = probe.RootElement.GetProperty("streams");
        Assert.Equal("30", streams[0].GetProperty("nb_frames").GetString());
        Assert.Equal("0.500000", streams[1].GetProperty("duration").GetString());
    }

    [Theory]
    [InlineData(44100, VideoCodec.H264, false)]
    [InlineData(48000, VideoCodec.Hevc, false)]
    [InlineData(44100, VideoCodec.Hevc, true)]
    [InlineData(48000, VideoCodec.H264, true)]
    public async Task PreservesWaveRateAndStereoWithBothCodecs(int rate, VideoCodec codec, bool hardware)
    {
        using var fixture = new AudioFixture(1);
        var source = Path.Combine(fixture.DirectoryPath, "立体声.wav");
        var video = Path.Combine(fixture.DirectoryPath, "转码.mp4");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-i", fixture.Path, "-ar", rate.ToString(), source);
        await ExportTools.EncodeAsync(source, video, 1, new(Codec: codec, EncodeMode: hardware ? HardwareMode.Auto : HardwareMode.Cpu),
            frameRate: new(30000, 1001));
        using var probe = await ExportTools.ProbeAsync(video);
        var streams = probe.RootElement.GetProperty("streams");
        var picture = streams[0];
        var audio = streams[1];
        var encoder = picture.GetProperty("tags").GetProperty("encoder").GetString()!;
        output.WriteLine(encoder);
        if (hardware && OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("NANOVIDEO_TEST_VIDEOTOOLBOX") == "1")
        {
            Assert.Contains("videotoolbox", encoder);
        }
        Assert.Equal(codec == VideoCodec.Hevc ? "hevc" : "h264", picture.GetProperty("codec_name").GetString());
        Assert.Equal("bt709", picture.GetProperty("color_space").GetString());
        Assert.Equal("30000/1001", picture.GetProperty("avg_frame_rate").GetString());
        Assert.Equal("30", picture.GetProperty("nb_frames").GetString());
        Assert.Equal("aac", audio.GetProperty("codec_name").GetString());
        Assert.Equal(rate.ToString(), audio.GetProperty("sample_rate").GetString());
        Assert.Equal(2, audio.GetProperty("channels").GetInt32());
        Assert.Equal("1.000000", audio.GetProperty("duration").GetString());
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-xerror", "-i", video, "-f", "null", "-");
    }

    private static Task<string> PacketsAsync(string file) =>
        ExportTools.RunAsync("ffprobe", "-v", "error", "-select_streams", "a:0", "-show_packets",
            "-show_data_hash", "sha256", "-show_entries",
            "packet=pts,dts,duration,size,data_hash,flags:packet_side_data=side_data_type,skip_samples,discard_padding",
            "-of", "json", file);
}
