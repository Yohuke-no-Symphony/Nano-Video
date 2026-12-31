using System.Collections.Immutable;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>Input snapshot resolved by the host before each frame. Components receive only their own parameters, bound values and object IDs.</summary>
public sealed record ComponentInputs(Guid InstanceId, Guid ObjectId)
{
    [System.Text.Json.Serialization.JsonIgnore]
    internal RigParameterWriter? Commands { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public RigParameterWriter Animator => Commands ?? throw new InvalidOperationException(nameof(Animator));

    // Disabled slots retain their index in the host's effect order.
    public ImmutableArray<ComponentMaterial> Materials { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore]
    public ComponentMaterial Material => Materials.IsDefaultOrEmpty
        ? throw new InvalidOperationException(Localization.LanguageCatalog.Get("ComponentMaterialMissing"))
        : Materials[0];

    public string? InstancePath { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ComponentFields? Fields { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IDisposable? Resources { get; init; }
    public IReadOnlyDictionary<string, PropertyValue> Parameters { get; init; } =
        ImmutableDictionary<string, PropertyValue>.Empty;
    public IReadOnlyDictionary<string, double> Music { get; init; } = ImmutableDictionary<string, double>.Empty;
    public IReadOnlyDictionary<string, Guid> Objects { get; init; } = ImmutableDictionary<string, Guid>.Empty;
    public IReadOnlyDictionary<string, float[]> Series { get; init; } = ImmutableDictionary<string, float[]>.Empty;

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<string, ImmutableArray<TextTimingSnapshot>>? TextSources { get; init; }

    public TextTimingSnapshot? GetTextTiming(string key) => GetTextTimings(key).FirstOrDefault();

    public ImmutableArray<TextTimingSnapshot> GetTextTimings(string key) =>
        TextSources?.TryGetValue(key, out var snapshots) == true ? snapshots : [];

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<string, MediaSourceSnapshot>? MediaSources { get; init; }

    public MediaSourceSnapshot? GetMediaSource(string key) => MediaSources?.GetValueOrDefault(key);

    public MediaSourceSnapshot? GetAudioSource(string key) =>
        GetMediaSource(key) is { Kind: AssetKind.Audio } source ? source : null;

    public MediaSourceSnapshot? GetImageSource(string key) =>
        GetMediaSource(key) is { Kind: AssetKind.Image } source ? source : null;

    public MediaSourceSnapshot? GetMidiSource(string key) =>
        GetMediaSource(key) is { Kind: AssetKind.Midi } source ? source : null;
}
