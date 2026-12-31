using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>A shared music source. Assets use source time and tracks map through the active clip. Unspecified sources use beats in composition time.</summary>
public sealed record MusicController(Guid Id, string Name)
{
    public Guid? AssetId { get; init; }
    public Guid? TrackId { get; init; }
    public BeatMap? Beats { get; init; }
    public Dictionary<Guid, BeatMap> AssetBeats { get; init; } = [];
    public double LowHz { get; init; } = 35;
    public double HighHz { get; init; } = 160;
    public VideoTime PulseSeconds { get; init; } = .08;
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

    /// <summary>A track can reuse several assets. Each asset records beats in its own audio source time.</summary>
    public BeatMap? BeatsFor(Guid assetId) => TrackId.HasValue && AssetBeats.TryGetValue(assetId, out var map)
        ? map : Beats;
}
