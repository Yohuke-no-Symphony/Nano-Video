using NanoVideo.Core.Projects;
using NanoVideo.Media;
using NanoVideo.Media.Tests;

namespace NanoVideo.Export.Tests;

public sealed class SilentVideoTests
{
    [Theory]
    [InlineData(.1, 6)]
    [InlineData(.100001, 7)]
    public async Task RangeWithLargeStartDoesNotAddAnExtraFrameForSubtractionNoise(double length, int expected)
    {
        using var folder = new AudioFixture();
        var path = Path.Combine(folder.DirectoryPath, "interval.mp4");
        const double START = 39.95;
        var document = new ProjectDocument("Range", 64, 36, new(60)) { Range = new(START, START + length) };
        var buffer = new byte[64 * 36 * 4];
        await FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), path, null, document,
            document.Range.Duration(100), (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(buffer));
        using var probe = await ExportTools.ProbeAsync(path);
        Assert.Equal(expected.ToString(), probe.RootElement.GetProperty("streams")[0].GetProperty("nb_frames").GetString());
    }

    [Fact]
    public async Task SelectedMixStartsAtZeroAndCleansTemporaryPcmEvenOnFailure()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "mixed.mp4");
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, input.Path, true);
        var clip = new Clip(Guid.NewGuid(), "A", ClipKind.Audio, 1, 2) { Volume = .5, AssetId = asset.Id };
        var audio = new Track(Guid.NewGuid(), "A", TrackKind.Standard) { Clips = [clip] };
        var document = new ProjectDocument("Range", 64, 36, new(30))
        {
            Range = new(1, 1.5, true), Assets = [asset], Sequence = new() { Tracks = [audio] }
        };
        using var mix = await AudioMix.LoadAsync(document, a => a.Path);
        var options = new VideoExportOptions(Mix: new(AudioMix.SAMPLE_RATE,
            (stream, token) => mix.WriteAsync(stream, 1, .5, token)));
        var buffer = new byte[64 * 36 * 4];
        await FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), path, null, document, .5,
            (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(buffer), options: options);
        using var result = await AudioSource.LoadAsync(path);
        Assert.InRange(result.Analyze(.25).Energy, .165f, .19f);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), path, null, document, .5,
                (_, _) => throw new InvalidDataException(), options: options with { Overwrite = true }));
        Assert.Empty(Directory.EnumerateFiles(input.DirectoryPath, ".nanovideo-*"));
    }

    [Fact]
    public async Task SilentTimelineHasPicturesAndChaptersWithoutAnAudioInput()
    {
        using var folder = new AudioFixture();
        var path = Path.Combine(folder.DirectoryPath, "silent.mp4");
        var document = new ProjectDocument("Silent", 64, 36, new(30));
        var buffer = new byte[64 * 36 * 4];
        await FfmpegVideoWriter.ExportAsync(MediaTools.Resolve("ffmpeg"), path, null, document, 1,
            (_, _) => Task.FromResult<ReadOnlyMemory<byte>>(buffer),
            options: new(EncodeMode: HardwareMode.Cpu, Chapters: [new(0, "I"), new(.5, "II")]));
        using var result = await ExportTools.ProbeAsync(path);
        var streams = result.RootElement.GetProperty("streams").EnumerateArray();
        Assert.DoesNotContain(streams, x => x.GetProperty("codec_type").GetString() == "audio");
        var video = Assert.Single(streams, x => x.GetProperty("codec_type").GetString() == "video");
        Assert.Equal("30", video.GetProperty("nb_frames").GetString());
        Assert.Equal(2, result.RootElement.GetProperty("chapters").GetArrayLength());
    }
}
