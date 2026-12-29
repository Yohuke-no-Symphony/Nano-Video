using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>源媒体时间，左闭右开。片段创建时复制该区间，不依赖后续浏览状态。</summary>
public sealed record SourceSelection(Guid AssetId, double In, double Out, SourceStreams Streams = SourceStreams.All)
{
    [JsonIgnore]
    public double Duration => Out - In;

    [JsonIgnore]
    public bool IsValid => AssetId != Guid.Empty && double.IsFinite(In) && double.IsFinite(Out) &&
        In >= 0 && Out > In && Enum.IsDefined(Streams);

    public bool Accepts(ProjectAsset asset, double? duration = null) =>
        IsValid && asset.Id == AssetId && Enum.IsDefined(asset.Kind) &&
        (duration is not { } length || length > 0 && double.IsFinite(length) && Out <= length + 1e-8) && Streams switch
        {
            SourceStreams.VideoOnly => SourceCompatibility.Accepts(AssetKind.Image, asset.Kind),
            SourceStreams.AudioOnly => SourceCompatibility.Accepts(AssetKind.Audio, asset.Kind),
            _ => true
        };
}
