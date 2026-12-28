using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using VisualMusic.Media;
using VisualMusic.Media.Tests;

namespace VisualMusic.Export.Tests;

public sealed class MasterTrackTests
{
    [Fact]
    public async Task SoloingAnAnalysisTrackDoesNotChangeTheExportedAudio()
    {
        using var audio = new AudioFixture(1);
        using var silent = new AudioFixture(2, silent: true);
        var file = ProjectCreationService.Create(audio.DirectoryPath, new("多轨", 320, 180, new(24)),
            masterAudio: audio.Path, masterDuration: 1);
        file = AssetCatalog.Import(file, silent.Path);
        var output = Path.Combine(audio.DirectoryPath, "out.mp4");
        using var player = new AudioPlayer("dummy");
        player.Play(silent.Path);
        await VideoExport.RunAsync(file, output, default);
        using var exported = await AudioSource.LoadAsync(output);
        Assert.InRange(exported.DurationSeconds, .98, 1.05);
        Assert.True(exported.Analyze(.25).Energy > .1);
        Assert.True(exported.Analyze(.8).Energy < .001);
    }

    [Fact]
    public async Task TwoTracksExportTheAudibleMixWithNoMasterAndPreserveOffsets()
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
                MasterId = null,
                Sequence = new()
                {
                    Tracks =
                    [
                        new(Guid.NewGuid(), "1", TrackKind.Audio) { Clips = [first] },
                        new(Guid.NewGuid(), "2", TrackKind.Audio) { Clips = [second] }
                    ]
                }
            }
        };
        var output = Path.Combine(audio.DirectoryPath, "mix.mp4");
        await VideoExport.RunAsync(file, output, default);
        using var exported = await AudioSource.LoadAsync(output);
        Assert.InRange(exported.DurationSeconds, 1.245, 1.28);
        Assert.InRange(exported.Analyze(.10).Energy, .08f, .10f);
        Assert.InRange(exported.Analyze(.65).Energy, .16f, .19f);
        Assert.InRange(exported.Analyze(.9).Energy, 0, .001f);
    }
}
