using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>A half-open interval in source media time. Clips copy the range on creation independently of later browser state.</summary>
public sealed record SourceSelection(Guid AssetId, VideoTime In, VideoTime Out, SourceStreams Streams = SourceStreams.All)
{
    [JsonIgnore]
    public VideoTime Duration => Out - In;

    [JsonIgnore]
    public bool IsValid => AssetId != Guid.Empty && double.IsFinite(In) && double.IsFinite(Out) &&
        In >= 0 && Out > In && Enum.IsDefined(Streams);

    public bool Accepts(ProjectAsset asset, VideoTime? duration = null) =>
        IsValid && asset.Id == AssetId && Enum.IsDefined(asset.Kind) &&
        (duration is not { } length || length > 0 && double.IsFinite(length) && Out <= length + 1e-8) && Streams switch
        {
            SourceStreams.VideoOnly => SourceCompatibility.Accepts(AssetKind.Image, asset.Kind),
            SourceStreams.AudioOnly => SourceCompatibility.Accepts(AssetKind.Audio, asset.Kind),
            _ => true
        };
}
