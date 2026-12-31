using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Snapshot of source properties for the inspector. Owner and Label are for display only.</summary>
public sealed record CompositionField(CompositionAddress Address, string Owner)
{
    public TimelineVariable? Variable { get; init; }
    public string[] Choices { get; init; } = [];
    public string? Label { get; init; }
    public PropertyValue? Value { get; init; }
    public string? Text { get; init; }
    public AssetKind? AssetKind { get; init; }
    public AssetKind? AlternativeAssetKind { get; init; }
    public Guid? AssetId { get; init; }
    public bool ProjectFont { get; init; }
    public bool Color { get; init; }
    public NumericLayout? Layout
    {
        get => field ?? (Color ? NumericLayout.PackedColor : Value is { IsValid: true } number ? NumericLayout.For(number.Count) : null);
        init;
    }
    public bool Toggle { get; init; }
    public bool Animatable { get; init; }
    public bool Drivable { get; init; }
    public Keyframe[] Keys { get; init; } = [];
    public PropertyDriver[] Drivers { get; init; } = [];

    public bool Accepts(AssetKind kind) => AssetKind == kind || AlternativeAssetKind == kind;
}
