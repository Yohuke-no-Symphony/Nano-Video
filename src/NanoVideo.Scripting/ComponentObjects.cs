using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>Checks object types against component declarations before inspection and offline evaluation without loading user assemblies.</summary>
public static class ComponentObjects
{
    public static AssetKind? SourceKind(ComponentObjectKind kind) => kind switch
    {
        ComponentObjectKind.AudioSource => AssetKind.Audio,
        ComponentObjectKind.ImageSource => AssetKind.Image,
        ComponentObjectKind.MidiSource => AssetKind.Midi,
        _ => null
    };

    public static bool Accepts(ComponentObjectKind kind, ProjectAsset asset) => kind switch
    {
        ComponentObjectKind.Any => true,
        ComponentObjectKind.Image => asset.Kind == AssetKind.Image,
        ComponentObjectKind.Video => asset.Kind == AssetKind.Video,
        ComponentObjectKind.Texture => SourceCompatibility.Accepts(AssetKind.Image, asset.Kind),
        ComponentObjectKind.Audio => SourceCompatibility.Accepts(AssetKind.Audio, asset.Kind),
        ComponentObjectKind.Midi => asset.Kind == AssetKind.Midi,
        _ => SourceKind(kind) is { } input && SourceCompatibility.Accepts(input, asset.Kind) &&
            (input != AssetKind.Audio || asset.Kind != AssetKind.Video || asset.ImportSettings?.VideoAudio != false)
    };

    public static bool Accepts(ComponentObjectKind kind, ProjectResource resource) => !resource.Missing && kind switch
    {
        ComponentObjectKind.Any => true,
        ComponentObjectKind.Material => resource.Extension == ".nvmat",
        ComponentObjectKind.TextStyle => resource.Extension == ".nvstyle",
        ComponentObjectKind.Font => resource.IsFont,
        _ => false
    };

    public static bool Accepts(ComponentObjectKind kind, Clip clip) => kind switch
    {
        ComponentObjectKind.Any or ComponentObjectKind.Clip => true,
        ComponentObjectKind.TextClip or ComponentObjectKind.TextTiming => IsTextClip(clip),
        _ => SourceKind(kind) is { } input && SourceCompatibility.Accepts(input, clip)
    };

    public static bool Accepts(ComponentObjectKind kind, Track track) => kind switch
    {
        ComponentObjectKind.Any or ComponentObjectKind.Track => true,
        ComponentObjectKind.TextTrack or ComponentObjectKind.TextTiming => IsTextTrack(track),
        _ => track.Kind == TrackKind.Standard && SourceKind(kind) is { } input &&
            track.Clips.Any(clip => SourceCompatibility.Accepts(input, clip))
    };

    public static bool Accepts(ComponentObjectKind kind, ProjectDocument document, Guid id) =>
        document.Sequence.Tracks.Any(track => track.Id == id && Accepts(kind, track) ||
            track.Clips.Any(clip => clip.Id == id && Accepts(kind, clip))) ||
        document.Assets.Any(asset => asset.Id == id && Accepts(kind, asset)) ||
        document.Resources.Any(resource => resource.Id == id && Accepts(kind, resource));

    public static bool IsTextClip(Clip clip) => clip is { Kind: ClipKind.Text, Text: not null };

    public static bool IsTextTrack(Track track) => track.Kind == TrackKind.Standard && track.Clips.Any(IsTextClip);
}
