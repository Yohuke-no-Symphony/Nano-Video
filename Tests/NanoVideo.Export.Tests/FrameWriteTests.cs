using System.Diagnostics;
using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Media.Tests;
using Xunit.Abstractions;

namespace NanoVideo.Export.Tests;

public sealed class FrameWriteTests(ITestOutputHelper output) : IProgress<double>
{
    private readonly List<double> samples = [];

    void IProgress<double>.Report(double value)
    {
        samples.Add(value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WritesInOrderAndOnlyCompletesOnceTheTargetExists(bool hardware)
    {
        var full = Environment.GetEnvironmentVariable("NANOVIDEO_TEST_1080P") == "1";
        var duration = full ? 10 : 0.5;
        using var fixture = new AudioFixture(duration, true);
        var document = new ProjectDocument("横条测试", full ? 1920 : 320, full ? 1080 : 180, new(60));
        var destination = Path.Combine(fixture.DirectoryPath, "frames.mp4");
        var bytes = new byte[document.Width * document.Height * 4];
        var expected = 0L;
        var clock = Stopwatch.StartNew();
        await FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), destination, fixture.Path, document, duration,
            (frame, _) =>
            {
                Assert.Equal(expected++, frame.FrameIndex);
                var row = (int)(frame.FrameIndex % document.Height);
                var start = row * document.Width * 4;
                bytes.AsSpan(start, document.Width * 4).Fill(255);
                return Task.FromResult<ReadOnlyMemory<byte>>(bytes);
            }, this, options: new(EncodeMode: hardware ? HardwareMode.Auto : HardwareMode.Cpu));
        clock.Stop();
        using var probe = await ExportTools.ProbeAsync(destination);
        var picture = probe.RootElement.GetProperty("streams")[0];
        var encoder = picture.GetProperty("tags").GetProperty("encoder").GetString();
        output.WriteLine($"{encoder} {document.Width}x{document.Height}, {expected} frames, {clock.Elapsed.TotalSeconds:F3} s");
        Assert.Equal((long)(duration * 60), expected);
        Assert.Equal(expected.ToString(), picture.GetProperty("nb_frames").GetString());
        Assert.Equal(0, samples[0]);
        Assert.Equal(1, samples[^1]);
        Assert.True(samples.Zip(samples.Skip(1)).All(pair => pair.Second > pair.First));
        Assert.Empty(Directory.GetFiles(fixture.DirectoryPath, ".nanovideo-*"));
    }

    [Fact]
    public async Task RenderFailureLeavesThePreviousFileAndRemovesChapterData()
    {
        using var fixture = new AudioFixture(1);
        var destination = Path.Combine(fixture.DirectoryPath, "previous.mp4");
        await File.WriteAllTextAsync(destination, "previous");
        await Assert.ThrowsAsync<InvalidDataException>(() => FfmpegVideoWriter.ExportAsync(
            MediaTools.Resolve("ffmpeg"), destination, fixture.Path, new("测试", 320, 180, new(60)), 1,
            (_, _) => Task.FromResult(ReadOnlyMemory<byte>.Empty), this,
            options: new(Chapters: [new(0, "测试")], Overwrite: true)));
        Assert.DoesNotContain(1, samples);
        Assert.Equal("previous", await File.ReadAllTextAsync(destination));
        Assert.Empty(Directory.GetFiles(fixture.DirectoryPath, ".nanovideo-*"));
    }
}
