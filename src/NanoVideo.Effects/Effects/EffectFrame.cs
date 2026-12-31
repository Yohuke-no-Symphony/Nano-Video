using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Rendering.Effects;

/// <summary>Read-only frame input shared by effects. Notes, groups and ranges use zero-based track indices.</summary>
public sealed record EffectFrame(
    FrameContext Frame,
    float[] Spectrum,
    NoteEvent[] Notes,
    VideoTime[] Bars,
    string[] TrackNames,
    int[] Groups,
    int Chapter,
    VideoTime ChapterTime,
    VideoTime ChapterDuration,
    float AnchorX,
    float AnchorY,
    float Gain,
    uint Color,
    VideoTime SwitchTime,
    float Speed,
    string? Title = null,
    int[]? LowPitches = null,
    int[]? HighPitches = null,
    string[]? GroupNames = null,
    NoteLayout? Layout = null,
    float ArcHeight = 83,
    NoteGroupDefinition[]? Definitions = null,
    NoteStyle? Style = null)
{
    public FontResolver? Fonts { get; init; }
    public Vector2 Anchor { get; init; } = new(AnchorX, AnchorY);
    public float AnchorX { get => (float)Anchor.X; init => Anchor = Anchor with { X = value }; }
    public float AnchorY { get => (float)Anchor.Y; init => Anchor = Anchor with { Y = value }; }

    internal int[] TrackGroups() => NoteLayout.TrackGroups(Groups, Definitions, TrackNames.Length);

    internal uint GroupColor(int group)
    {
        if (Definitions is { } definitions && group < definitions.Length && definitions[group].Color != 0)
        {
            return definitions[group].Color;
        }
        return Color == 0 ? (uint)EffectInk.Gold : Color;
    }

    public int BarIndex
    {
        get
        {
            var index = Array.BinarySearch(Bars, Frame.TimeSeconds);
            return index >= 0 ? index : ~index - 1;
        }
    }

    internal float Band(int index, int count)
    {
        if (Spectrum.Length == 0)
        {
            return 0;
        }
        var source = (long)index * Spectrum.Length / count;
        return Math.Clamp(Spectrum[source] * Gain, 0, 1);
    }

    internal float Pulse
    {
        get
        {
            var bar = BarIndex;
            return bar >= 0 ? (float)Math.Exp(-5.8 * (Frame.TimeSeconds - Bars[bar])) : 0;
        }
    }
}
