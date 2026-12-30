namespace NanoVideo.Core.Projects;

/// <summary>Determines which data types a media asset or clip can supply to a node.</summary>
public static class SourceCompatibility
{
    /// <summary>Video may supply both images and embedded audio. Probe the source to detect actual audio streams.</summary>
    public static bool Accepts(AssetKind input, AssetKind asset) =>
        asset == input || asset == AssetKind.Video && input is AssetKind.Image or AssetKind.Audio;

    /// <summary>Filters binding candidates by the current content of the clip.</summary>
    public static bool Accepts(AssetKind input, Clip clip) => input switch
    {
        AssetKind.Audio => clip.HasSound,
        AssetKind.Midi => clip.Kind == ClipKind.Midi,
        AssetKind.Image => clip.HasPicture,
        _ => false
    };
}
