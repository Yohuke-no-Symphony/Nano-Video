using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Music;

internal sealed record MusicOrigin(string Label, Guid? TrackId, Guid? AssetId, ProjectAsset[] Assets)
{
    public override string ToString() => Label;

    public string Icon => TrackId.HasValue ? "Timeline" :
        Assets.Length == 0 ? "Clock" : AssetIcons.Media(Assets[0]);

    internal static bool ProvidesChannels(ProjectAsset item) => item.Kind == AssetKind.Midi &&
        (item.Origin is not null || !Path.GetExtension(item.Path).Equals(".nvasset", StringComparison.OrdinalIgnoreCase));

    internal MusicController Apply(MusicController controller, BeatMap? beats = null) => controller with
    {
        AssetId = AssetId, TrackId = TrackId, Beats = beats, AssetBeats = [],
        MidiChannel = Assets.Any(ProvidesChannels) ? controller.MidiChannel : null
    };

    public static MusicOrigin[] Choices(ProjectDocument document)
    {
        var choices = new List<MusicOrigin> { new(UiLanguage.Get("MusicManual"), null, null, []) };
        var assets = document.Assets.Where(asset => asset.Kind is AssetKind.Audio or AssetKind.Midi or AssetKind.Video)
            .ToDictionary(asset => asset.Id);
        foreach (var asset in assets.Values)
        {
            choices.Add(new(UiLanguage.Format("MusicAsset", asset.Name), null, asset.Id, [asset]));
        }
        var sequence = document.Sequence;
        var byTrack = sequence.Tracks.SelectMany(track => sequence.Hierarchy(track)
            .Select(parent => (Parent: parent.Id, Track: track))).ToLookup(item => item.Parent, item => item.Track);
        foreach (var track in sequence.Tracks)
        {
            var sources = byTrack[track.Id].SelectMany(row => row.Clips)
                .Where(clip => clip.Kind is ClipKind.Audio or ClipKind.Video or ClipKind.Midi)
                .OrderBy(clip => clip.Start).Select(clip => clip.AssetId).OfType<Guid>().Distinct()
                .Select(id => assets.GetValueOrDefault(id)).OfType<ProjectAsset>().ToArray();
            if (sources.Length != 0)
            {
                choices.Add(new(UiLanguage.Format("MusicTrack", track.Name), track.Id, null, sources));
            }
        }
        foreach (var source in sequence.Controllers)
        {
            if (!choices.Any(choice => choice.AssetId == source.AssetId && choice.TrackId == source.TrackId))
            {
                choices.Add(new(UiLanguage.Get("MusicMissing"), source.TrackId, source.AssetId, []));
            }
        }
        return [.. choices];
    }
}
