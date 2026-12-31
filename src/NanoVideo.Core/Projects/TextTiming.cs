using System.Globalization;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

public static class TextTiming
{
    public static bool Valid(TextLayer layer)
    {
        if (layer.Content is null || layer.CueMotions is null || layer.Timing is null || layer.CueMotions.Any(group => group is null ||
            group.Any(curve => !ValidCurve(curve)) || group.DistinctBy(curve => curve.Property).Count() != group.Length))
        {
            return false;
        }
        if (layer.Timing.Length == 0)
        {
            return true;
        }
        var boundaries = StringInfo.ParseCombiningCharacters(layer.Content).Append(layer.Content.Length).ToHashSet();
        var end = 0;
        var time = 0d;
        foreach (var cue in layer.Timing)
        {
            if (cue is null || cue.Start < end || cue.Length <= 0 || cue.Length > layer.Content.Length - cue.Start ||
                !boundaries.Contains(cue.Start) || !boundaries.Contains(cue.End) ||
                !double.IsFinite(cue.StartSeconds) || !double.IsFinite(cue.EndSeconds) ||
                cue.StartSeconds < time || cue.EndSeconds <= cue.StartSeconds ||
                cue.Motion < 0 || cue.Motion >= Math.Max(1, layer.CueMotions.Length))
            {
                return false;
            }
            time = cue.EndSeconds;
            end = cue.End;
        }
        return true;
    }

    private static bool ValidCurve(AnimationCurve curve)
    {
        if (curve?.Keys is not { Length: > 0 })
        {
            return false;
        }
        var channels = curve.Property switch
        {
            nameof(GlyphTransform.Offset) or nameof(GlyphTransform.Scale) => 2,
            nameof(GlyphTransform.Rotation) or nameof(GlyphTransform.Opacity) => 1,
            _ => 0
        };
        var last = double.NegativeInfinity;
        foreach (var key in curve.Keys)
        {
            if (key is not { IsValid: true } || key.Channels != channels || key.Position is < 0 or > 1 || key.Position <= last)
            {
                return false;
            }
            last = key.Position;
        }
        return true;
    }

    public static TextLayer Set(TextLayer layer, int start, int end, VideoTime from, VideoTime to)
    {
        var before = layer.Timing.Where(cue => cue.End <= start);
        var after = layer.Timing.Where(cue => cue.Start >= end);
        var motion = layer.Timing.FirstOrDefault(cue => cue.End > start && cue.Start < end)?.Motion ?? 0;
        var next = layer with { Timing = [.. before, new(start, end - start, from, to) { Motion = motion }, .. after] };
        if (layer.Timing.Any(cue => cue.Start < start && cue.End > start || cue.Start < end && cue.End > end) || !Valid(next))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("TextTimingConflict"));
        }
        return layer.Timing.SequenceEqual(next.Timing) ? layer : next;
    }

    public static TextLayer Split(TextLayer layer, int offset)
    {
        var index = Array.FindIndex(layer.Timing, c => c.Start < offset && offset < c.End);
        if (index < 0)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("TextTimingConflict"));
        }
        var cue = layer.Timing[index];
        var elements = StringInfo.ParseCombiningCharacters(layer.Content[cue.Start..cue.End]);
        var count = Array.IndexOf(elements, offset - cue.Start);
        var time = cue.StartSeconds + (cue.EndSeconds - cue.StartSeconds) * count / elements.Length;
        var next = layer with
        {
            Timing = [.. layer.Timing.Take(index), cue with { Length = offset - cue.Start, EndSeconds = time },
                cue with { Start = offset, Length = cue.End - offset, StartSeconds = time }, .. layer.Timing.Skip(index + 1)]
        };
        return Valid(next) ? next : throw new InvalidOperationException(LanguageCatalog.Get("TextTimingConflict"));
    }

    internal static TextCue[] Remap(TextLayer layer, string value, int prefix, int suffix)
    {
        if (layer.Timing.Length == 0)
        {
            return [];
        }
        var delta = value.Length - layer.Content.Length;
        var boundaries = StringInfo.ParseCombiningCharacters(value).Append(value.Length).ToHashSet();
        List<TextCue> result = [];
        foreach (var cue in layer.Timing)
        {
            // Keep the new text when the edit lies inside a single range. Never guess across a deleted boundary.
            var start = cue.Start >= layer.Content.Length - suffix ? cue.Start + delta : cue.Start;
            var end = cue.End <= prefix ? cue.End : cue.End + delta;
            if ((cue.End <= prefix || cue.Start >= layer.Content.Length - suffix ||
                cue.Start <= prefix && cue.End >= layer.Content.Length - suffix) &&
                start < end && boundaries.Contains(start) && boundaries.Contains(end))
            {
                result.Add(cue with { Start = start, Length = end - start });
            }
        }
        return [.. result];
    }
}
