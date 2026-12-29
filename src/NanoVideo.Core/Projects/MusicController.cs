using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>共享音乐来源。素材使用源时钟，轨道根据活动片段换算，未指定来源时使用合成时钟上的拍点。</summary>
public sealed record MusicController(Guid Id, string Name)
{
    public Guid? AssetId { get; init; }
    public Guid? TrackId { get; init; }
    public BeatMap? Beats { get; init; }
    public Dictionary<Guid, BeatMap> AssetBeats { get; init; } = [];
    public double LowHz { get; init; } = 35;
    public double HighHz { get; init; } = 160;
    public double PulseSeconds { get; init; } = .08;
    public int? MidiChannel { get; init; }
    public int? MidiTrack { get; init; }
    public int? Pitch { get; init; }

    [JsonIgnore]
    public bool IsValid => Id != Guid.Empty && !string.IsNullOrWhiteSpace(Name) &&
        AssetId != Guid.Empty && TrackId != Guid.Empty && !(AssetId.HasValue && TrackId.HasValue) &&
        double.IsFinite(LowHz) && double.IsFinite(HighHz) && LowHz >= 0 && HighHz > LowHz &&
        double.IsFinite(PulseSeconds) && PulseSeconds > 0 &&
        MidiChannel is not (< 1 or > 16) && MidiTrack is not < 0 && Pitch is not (< 0 or > 127) &&
        Beats is not { IsValid: false } && AssetBeats is not null &&
        AssetBeats.All(item => item.Key != Guid.Empty && item.Value is { IsValid: true });

    /// <summary>同一轨道中可复用多个素材，每个素材以自身音轨的原始时间记录拍点。</summary>
    public BeatMap? BeatsFor(Guid assetId) => TrackId.HasValue && AssetBeats.TryGetValue(assetId, out var map)
        ? map : Beats;
}
