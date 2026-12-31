using System.Runtime.CompilerServices;
using System.Text.Json;
using NanoVideo.Core.Projects;

namespace NanoVideo.Rendering.Effects;

/// <summary>Optional draw node styles. Group and track styles follow score order. Missing entries use the generic layout.</summary>
public sealed record NoteStyle
{
    private static readonly ConditionalWeakTable<string, NoteStyle> parsed = new();

    public bool SplitTitlePrefix { get; init; }
    public int? Bands { get; init; }
    public VideoTime HoldSeconds { get; init; }
    public float Lift { get; init; }
    public float LiftStart { get; init; }
    public float LiftEnd { get; init; }
    public NoteRowLabel[] IntroLabels { get; init; } = [];
    public NoteTrackStyle[] Tracks { get; init; } = [];
    public NoteGroupStyle[] Groups { get; init; } = [];

    public static NoteStyle? Read(IReadOnlyDictionary<string, string> settings)
    {
        if (!settings.TryGetValue(nameof(NoteStyle), out var json))
        {
            return null;
        }
        // Preview and export may evaluate a node concurrently. Reuse parsed results only for identical configuration strings.
        return parsed.GetValue(json, static value =>
        {
            try
            {
                var style = JsonSerializer.Deserialize<NoteStyle>(value);
                if (style is null || style.Tracks is null || style.Groups is null || style.IntroLabels is null ||
                    style.Bands is <= 0 || style.HoldSeconds < 0 || style.LiftEnd < style.LiftStart ||
                    style.Tracks.Any(t => t is null || t.ColorIndex < 0 || t.DurationScale <= 0 || t.Gap < 0 ||
                        t.HalfHeight <= 0 || t.IntroHalfHeight <= 0) ||
                    style.Groups.Any(g => g?.AdditionalColors is null || g.LabelRows < 0) ||
                    style.IntroLabels.Any(l => l is null || l.Group < 0 || l.ColorIndex < 0))
                {
                    throw new InvalidDataException(nameof(NoteStyle));
                }
                return style;
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException(nameof(NoteStyle), ex);
            }
        });
    }
}
