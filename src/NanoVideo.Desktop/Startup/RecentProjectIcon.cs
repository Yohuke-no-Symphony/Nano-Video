using System.Globalization;
using System.Text;
using Avalonia.Media;

namespace NanoVideo.Desktop.Startup;

internal sealed class RecentProjectIcon
{
    public string Initials { get; }
    internal IBrush Light { get; }
    internal IBrush Dark { get; }

    internal RecentProjectIcon(string name)
    {
        var title = name.Trim().Normalize(NormalizationForm.FormC);
        Initials = Abbreviate(title);

        // Use FNV-1a over normalized UTF-8 for a stable, path-independent hue.
        const uint OFFSET = 2166136261;
        const uint PRIME = 16777619;
        var hash = OFFSET;
        foreach (var octet in Encoding.UTF8.GetBytes(title))
        {
            hash = unchecked((hash ^ octet) * PRIME);
        }
        var hue = hash % 360;
        Light = new SolidColorBrush(new HslColor(1, hue, .50, .82).ToRgb());
        Dark = new SolidColorBrush(new HslColor(1, hue, .38, .32).ToRgb());
    }

    private static string Abbreviate(string name)
    {
        var offsets = StringInfo.ParseCombiningCharacters(name);
        var first = new List<string>(2);
        var words = new List<string>(2);
        Rune? previous = null;
        for (var i = 0; i < offsets.Length; i++)
        {
            var rune = Rune.GetRuneAt(name, offsets[i]);
            if (!Rune.IsLetterOrDigit(rune))
            {
                previous = null;
                continue;
            }

            var nextLower = i + 1 < offsets.Length && Rune.IsLower(Rune.GetRuneAt(name, offsets[i + 1]));
            var boundary = previous is null || Rune.IsUpper(rune) && (Rune.IsLower(previous.Value) || nextLower);
            var character = name[offsets[i]..(i + 1 < offsets.Length ? offsets[i + 1] : name.Length)];
            if (first.Count < 2)
            {
                first.Add(character);
            }
            if (boundary)
            {
                words.Add(character);
                if (words.Count == 2)
                {
                    return string.Concat(words).ToUpperInvariant();
                }
            }
            previous = rune;
        }
        if (first.Count > 0)
        {
            return string.Concat(first).ToUpperInvariant();
        }
        return offsets.Length switch
        {
            0 => "?",
            > 2 => name[..offsets[2]],
            _ => name
        };
    }
}
