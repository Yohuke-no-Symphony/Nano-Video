using NanoVideo.Core.Scripting;

namespace NanoVideo.Core.Projects;

/// <summary>Main content is mutually exclusive throughout the inheritance hierarchy. Empty hosts have no main content.</summary>
[DisallowMultipleComponent]
public abstract record ContentComponent : ClipComponent
{
    public abstract ClipKind Kind { get; }
    public Guid? AssetId { get; init; }
    public bool Enabled { get; init; } = true;
    public bool IncludeAudio { get; init; } = true;

    public static ContentComponent? Create(ClipKind kind) => kind switch
    {
        ClipKind.Empty => null,
        ClipKind.Rig => new RigContent(),
        ClipKind.Text => new TextContent(),
        ClipKind.Shape => new ShapeContent(),
        ClipKind.Image => new ImageContent(),
        ClipKind.Video => new MovieContent(),
        ClipKind.Audio => new AudioContent(),
        ClipKind.Midi => new MidiContent(),
        ClipKind.Effect => new GeneratorContent(),
        ClipKind.Composition => new CompositionContent(),
        ClipKind.Adjustment => new AdjustmentContent(),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
