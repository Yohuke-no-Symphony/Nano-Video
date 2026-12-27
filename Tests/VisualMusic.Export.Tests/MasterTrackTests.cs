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
        var file = ProjectCreationService.Create(audio.DirectoryPath, new("多轨", 320, 180, new(24)));
        file = AssetCatalog.Import(AssetCatalog.Import(file, audio.Path), silent.Path);
        var output = Path.Combine(audio.DirectoryPath, "out.mp4");
        using var player = new AudioPlayer("dummy");
        player.Play(silent.Path);
        await VideoExport.RunAsync(file, output, default);
        using var exported = await AudioSource.LoadAsync(output);
        Assert.InRange(exported.DurationSeconds, .98, 1.05);
        Assert.True(exported.Analyze(.25).Energy > .1);
        Assert.True(exported.Analyze(.8).Energy < .001);
    }
}
