using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private IEnumerable<DriverSource> MusicSources(ProjectDocument? document = null)
    {
        document ??= Document;
        var sequence = document.Sequence;
        foreach (var controller in sequence.Controllers)
        {
            var kinds = controller.AssetId is { } id
                ? document.Assets.Where(a => a.Id == id).Select(a => a.Kind).ToHashSet()
                : sequence.Tracks.Where(t => sequence.Hierarchy(t).Any(p => p.Id == controller.TrackId))
                    .SelectMany(t => t.Clips).Select(c => c.Kind).Where(k => k is ClipKind.Audio or ClipKind.Midi or ClipKind.Video)
                    .Select(k => k == ClipKind.Midi ? AssetKind.Midi : AssetKind.Audio).ToHashSet();
            var audio = kinds.Contains(AssetKind.Audio) || kinds.Contains(AssetKind.Video);
            var midi = kinds.Contains(AssetKind.Midi);
            foreach (var output in Enum.GetValues<MusicOutput>())
            {
                var available = output switch
                {
                    MusicOutput.Energy or MusicOutput.Peak or MusicOutput.Rms or MusicOutput.BandPeak or MusicOutput.BandRms => audio,
                    MusicOutput.Pulse or MusicOutput.Beat or MusicOutput.BeatPhase or MusicOutput.Bpm =>
                        midi || controller.Beats is { Points.Length: > 0 } || controller.AssetBeats.Count > 0,
                    _ => midi
                };
                if (available)
                {
                    var label = $"{controller.Name} · {UiLanguage.Get("Music" + output)}";
                    yield return new(label, 1, null, controller.Id, output.ToString(), true);
                }
            }
        }
    }
}
