using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Media.Tests;

namespace NanoVideo.Export.Tests;

public sealed class AudioMixExportTests
{
    [Fact]
    public async Task AuditioningAnAssetDoesNotChangeTheExportedAudio()
    {
        using var audio = new AudioFixture(1);
        using var silent = new AudioFixture(2, silent: true);
        var file = ProjectCreationService.Create(audio.DirectoryPath, new("多轨", 320, 180, new(24)));
        file = ExportTools.AddAudioClip(file, audio.Path, 1);
        file = AssetCatalog.Import(file, silent.Path);
        var output = Path.Combine(audio.DirectoryPath, "out.mp4");
        using var device = new ControlledAudioOutput();
        using var player = new AudioPlayer(() => device);
        player.Play(silent.Path);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (player.IsPlaying && device.Queued == 0)
        {
            await Task.Delay(5, timeout.Token);
        }
        Assert.Null(player.Error);
        Assert.True(player.IsPlaying);
        await VideoExport.RunAsync(file, output, default);
        Assert.True(player.IsPlaying);
        using var exported = await AudioSource.LoadAsync(output);
        Assert.InRange(exported.DurationSeconds.TotalSeconds, .98, 1.05);
        Assert.True(exported.Analyze(.25).Energy > .1);
        Assert.True(exported.Analyze(.8).Energy < .001);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(.375)]
    public async Task TwoTracksExportTheAudibleMixAndPreserveOffsets(double previewVolume)
    {
        using var audio = new AudioFixture(1);
        var file = AssetCatalog.Import(ProjectCreationService.Create(audio.DirectoryPath, new("混音", 160, 90, new(24))), audio.Path);
        var source = Assert.Single(file.Document.Assets);
        var first = new Clip(Guid.NewGuid(), "1", ClipKind.Audio, 0, 1) { AssetId = source.Id, Volume = .25 };
        var second = first with { Id = Guid.NewGuid(), Start = .25, Volume = .5 };
        file = file with
        {
            Document = file.Document with
            {
                Sequence = new()
                {
                    Tracks =
                    [
                        new(Guid.NewGuid(), "1", TrackKind.Standard) { Clips = [first] },
                        new(Guid.NewGuid(), "2", TrackKind.Standard) { Clips = [second] }
                    ]
                }
            }
        };
        using var mix = await AudioMix.LoadAsync(file.Document, asset => AssetCatalog.ResolvePlayback(file, asset));
        using var device = new ControlledAudioOutput();
        using var player = new AudioPlayer(() => device) { Volume = previewVolume };
        player.Play(mix, 0, 1.25);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (player.IsPlaying && player.QueueSample is null)
        {
            await Task.Delay(5, timeout.Token);
        }
        Assert.Null(player.Error);
        Assert.True(player.IsPlaying);
        Assert.Equal((float)previewVolume, device.StartingGain);
        var output = Path.Combine(audio.DirectoryPath, "mix.mp4");
        await VideoExport.RunAsync(file, output, default);
        Assert.Equal((float)previewVolume, device.Gain);
        using var exported = await AudioSource.LoadAsync(output);
        Assert.InRange(exported.DurationSeconds.TotalSeconds, 1.245, 1.28);
        Assert.InRange(exported.Analyze(.10).Energy, .08f, .10f);
        Assert.InRange(exported.Analyze(.65).Energy, .16f, .19f);
        Assert.InRange(exported.Analyze(.9).Energy, 0, .001f);
    }
}
