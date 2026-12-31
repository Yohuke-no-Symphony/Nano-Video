using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

/// <summary>Checks object types against component declarations before inspection and offline evaluation without loading user assemblies.</summary>
public static class ComponentObjects
{
    public static bool Accepts(ComponentObjectKind kind, ProjectAsset asset) => kind switch
    {
        ComponentObjectKind.Any => true,
        ComponentObjectKind.Image => asset.Kind == AssetKind.Image,
        ComponentObjectKind.Video => asset.Kind == AssetKind.Video,
        ComponentObjectKind.Texture => SourceCompatibility.Accepts(AssetKind.Image, asset.Kind),
        ComponentObjectKind.Audio => SourceCompatibility.Accepts(AssetKind.Audio, asset.Kind),
        ComponentObjectKind.Midi => asset.Kind == AssetKind.Midi,
        _ => false
    };

    public static bool Accepts(ComponentObjectKind kind, ProjectResource resource) => !resource.Missing && kind switch
    {
        ComponentObjectKind.Any => true,
        ComponentObjectKind.Material => resource.Extension == ".nvmat",
        ComponentObjectKind.TextStyle => resource.Extension == ".nvstyle",
        ComponentObjectKind.Font => resource.IsFont,
        _ => false
    };

    public static bool Accepts(ComponentObjectKind kind, ProjectDocument document, Guid id) =>
        kind == ComponentObjectKind.TextTrack && document.Sequence.Tracks.Any(track => track.Id == id && IsTextTrack(track)) ||
        kind == ComponentObjectKind.TextClip && document.Sequence.Tracks.Any(track => track.Clips.Any(c => c.Id == id && IsTextClip(c))) ||
        kind is ComponentObjectKind.Any or ComponentObjectKind.Track && document.Sequence.Tracks.Any(track => track.Id == id) ||
        kind is ComponentObjectKind.Any or ComponentObjectKind.Clip &&
            document.Sequence.Tracks.Any(track => track.Clips.Any(clip => clip.Id == id)) ||
        document.Assets.Any(asset => asset.Id == id && Accepts(kind, asset)) ||
        document.Resources.Any(resource => resource.Id == id && Accepts(kind, resource));

    public static bool IsTextClip(Clip clip) => clip is { Kind: ClipKind.Text, Text: not null };

    public static bool IsTextTrack(Track track) => track.Kind == TrackKind.Standard && track.Clips.Any(IsTextClip);
}
