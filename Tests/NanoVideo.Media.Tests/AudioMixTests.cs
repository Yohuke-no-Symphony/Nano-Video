using System.Diagnostics;
using System.Runtime.InteropServices;
using NanoVideo.Core.Projects;

namespace NanoVideo.Media.Tests;

public sealed class AudioMixTests
{
    [Fact]
    public async Task MixesStereoFadesSpeedAndAutomationWithoutChangingAnalysis()
    {
        using var input = new AudioFixture();
        using (var writer = new BinaryWriter(File.OpenWrite(input.Path)))
        {
            writer.Seek(44, SeekOrigin.Begin);
            for (var i = 0; i < 48000; i++)
            {
                writer.Write((short)8192);
                writer.Write((short)-4096);
            }
        }
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, input.Path, true);
        var first = new Clip(Guid.NewGuid(), "A", ClipKind.Audio, 1, 1)
        {
            AssetId = asset.Id, Volume = .5, FadeIn = .5, FadeOut = .5
        };
        var second = first with
        {
            Id = Guid.NewGuid(), Start = 1.25, FadeIn = 0, FadeOut = 0, SourceIn = .5, Speed = 2,
            Curves = [new("Volume", [new(0, .5), new(.25, 1)])]
        };
        var group = new Track(Guid.NewGuid(), "G", TrackKind.Group) { Volume = .5, Solo = true };
        var left = new Track(Guid.NewGuid(), "A", TrackKind.Standard) { Clips = [first], ParentId = group.Id };
        var right = left with
        {
            Id = Guid.NewGuid(), Clips = [second], Curves = [new("Volume", [new(1.25, 1), new(1.5, .5)])]
        };
        var document = ProjectDocument.CreateDefault("mix") with
        {
            MasterId = asset.Id, Assets = [asset],
            Sequence = new()
            {
                Tracks =
                [
                    group, left, right, left with { Id = Guid.NewGuid(), Muted = true },
                    left with { Id = Guid.NewGuid(), ParentId = null }
                ]
            }
        };
        var cache = new AudioSourceCache(input.DirectoryPath);
        using var mix = await AudioMix.LoadAsync(document, a => a.Path, default, cache);
        Assert.True(mix.HasAudio);
        Assert.Null(mix.DirectSource(0, 2));
        Assert.Equal([0f, 0f], At(mix, .9));
        Assert.Equal([.09375f, -.046875f], At(mix, 1.25));
        Assert.Equal([.0625f, -.03125f], At(mix, 1.5));
        Assert.Equal([.03125f, -.015625f], At(mix, 1.75));
        Assert.Equal([0f, 0f], At(mix, 2.25));
        Assert.Equal([.1171875f, -.05859375f], At(mix, 1.375));
        using var pcm = new MemoryStream();
        await mix.WriteAsync(pcm, 1.125, .5);
        Assert.Equal(24000 * 8, pcm.Length);
        Assert.Equal(At(mix, 1.375), MemoryMarshal.Cast<byte, float>(pcm.ToArray()).Slice(24000, 2).ToArray());
        using var analysis = await cache.LoadAsync(input.Path);
        Assert.Equal(.0625f, analysis.Analyze(.5).Energy, 5);
        Assert.Equal(0, analysis.Analyze(1.5).Energy);
    }

    [Fact]
    public async Task VideoPlaysByDefaultAndDetachingOrMutingDoesNotDuplicateSound()
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "with-audio.mkv");
        using var encode = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList =
            {
                "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", "color=size=32x16:duration=2",
                "-i", input.Path, "-c:v", "ffv1", "-c:a", "copy", path
            }
        })!;
        await encode.WaitForExitAsync();
        Assert.Equal(0, encode.ExitCode);
        Assert.True((await MediaProbe.ReadAsync(path)).HasAudio);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, path, true);
        var picture = new Clip(Guid.NewGuid(), "画面", ClipKind.Video, 0, 2) { AssetId = asset.Id };
        var track = new Track(Guid.NewGuid(), "V", TrackKind.Standard) { Clips = [picture] };
        var document = ProjectDocument.CreateDefault("video") with { Assets = [asset], Sequence = new() { Tracks = [track] } };
        using var original = await AudioMix.LoadAsync(document, a => a.Path);
        Assert.True(original.HasAudio);
        var detached = track with { Clips = [picture with { IncludeAudio = false }] };
        using var silent = await AudioMix.LoadAsync(document with { Sequence = new() { Tracks = [detached] } },
            _ => throw new InvalidOperationException());
        Assert.False(silent.HasAudio);
        using var muted = await AudioMix.LoadAsync(document with
        {
            Sequence = new() { Tracks = [track with { Clips = [picture with { Muted = true }] }] }
        }, _ => throw new InvalidOperationException());
        Assert.False(muted.HasAudio);
        var audio = new Track(Guid.NewGuid(), "A", TrackKind.Standard)
        {
            Clips = [picture with { Id = Guid.NewGuid(), Kind = ClipKind.Audio }]
        };
        using var mix = await AudioMix.LoadAsync(document with { Sequence = new() { Tracks = [detached, audio] } }, a => a.Path);
        Assert.True(mix.HasAudio);
        Assert.Null(mix.DirectSource(0, 2));
        Assert.Contains(At(mix, .001), x => Math.Abs(x) > .01);
        Assert.Equal(At(original, .001), At(mix, .001));
    }

    [Theory]
    [InlineData(0, .25)]
    [InlineData(.25, 0)]
    public async Task VideoStreamOriginsSurviveSourceTrimRetimeAndSilence(double pictureDelay, double soundDelay)
    {
        using var input = new AudioFixture();
        var path = Path.Combine(input.DirectoryPath, "offset.mkv");
        using var encode = Process.Start(new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            ArgumentList =
            {
                "-nostdin", "-loglevel", "error",
                "-itsoffset", pictureDelay.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-f", "lavfi", "-i", "color=size=32x16:rate=20:duration=2",
                "-itsoffset", soundDelay.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "-i", input.Path, "-c:v", "ffv1", "-c:a", "copy", path
            }
        })!;
        await encode.WaitForExitAsync();
        Assert.Equal(0, encode.ExitCode);
        using var video = await VideoSource.OpenAsync(path);
        Assert.Equal(.5, (await video.GetFrameAsync(.501)).Seconds, 6);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, path, true);
        var clip = new Clip(Guid.NewGuid(), "延迟", ClipKind.Video, 1, .7)
        {
            AssetId = asset.Id, SourceIn = .125, Speed = 2, Volume = .5
        };
        var document = ProjectDocument.CreateDefault("同步") with
        {
            Assets = [asset],
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "V", TrackKind.Standard) { Clips = [clip] }] }
        };
        using var mix = await AudioMix.LoadAsync(document, a => a.Path);
        var expectedStart = 1 + (soundDelay - pictureDelay - clip.SourceIn) / clip.Speed;
        Assert.Equal([0f, 0f], At(mix, .999));
        Assert.Equal([0f, 0f], At(mix, 1.7));
        if (expectedStart > 1)
        {
            Assert.Equal([0f, 0f], At(mix, expectedStart - .002));
        }
        Assert.InRange(Math.Abs(At(mix, expectedStart + .375)[0]), .17f, .18f);
        Assert.Equal([0f, 0f], At(mix, expectedStart + .501));
    }

    [Fact]
    public async Task UsesAbsoluteTimelineClockForSilentAndMixedPlayback()
    {
        using var input = new AudioFixture(3);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Audio, input.Path, true);
        var track = new Track(Guid.NewGuid(), "A", TrackKind.Standard)
        {
            Clips = [new(Guid.NewGuid(), "A", ClipKind.Audio, 0, 3) { AssetId = asset.Id }]
        };
        var document = ProjectDocument.CreateDefault("audio") with { Assets = [asset], Sequence = new() { Tracks = [track] } };
        using var mix = await AudioMix.LoadAsync(document, a => a.Path);
        Assert.Equal(input.Path, mix.DirectSource(0, 3));
        Assert.Null(mix.DirectSource(1, 2));
        using var device = new ControlledAudioOutput();
        using var player = new AudioPlayer(() => device);
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        foreach (var source in new[] { AudioMix.Silent, mix })
        {
            player.Play(source, 1, 2.5);
            while (player.IsPlaying && player.PositionSeconds < 1.1)
            {
                device.Advance(960);
                await Task.Delay(10, deadline.Token);
            }
            Assert.Null(player.Error);
            Assert.True(player.IsPlaying);
            player.Pause();
            Assert.InRange(player.PositionSeconds, 1.1, 2.3);
            player.Seek(2);
            player.Resume();
            while (player.IsPlaying)
            {
                device.Advance(960);
                await Task.Delay(10, deadline.Token);
            }
            Assert.Null(player.Error);
            Assert.Equal(2.5, player.PositionSeconds);
        }
    }

    private static float[] At(AudioMix mix, double seconds)
    {
        var result = new float[2];
        mix.Read((long)(seconds * AudioMix.SAMPLE_RATE), result);
        return result;
    }
}
