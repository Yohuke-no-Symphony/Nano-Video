using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Workbench;

internal static class VideoFormats
{
    public static string[] Rates { get; } = ["24000/1001", "24", "25", "30000/1001", "30", "50", "60000/1001", "60"];

    public static string FormatRate(FrameRate rate) => rate.Denominator == 1
        ? rate.Numerator.ToString()
        : $"{rate.Numerator}/{rate.Denominator}";

    public static bool TryParseRate(string? text, out FrameRate rate)
    {
        var parts = text?.Split('/') ?? [];
        var denominator = 1;
        if (parts.Length is < 1 or > 2 || !int.TryParse(parts[0], out var numerator) || numerator <= 0 ||
            parts.Length == 2 && (!int.TryParse(parts[1], out denominator) || denominator <= 0))
        {
            rate = null!;
            return false;
        }
        rate = new(numerator, denominator);
        return true;
    }
}
