using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

internal sealed record TextCluster(string Content, TextStyle Style, SKFont Font, SKTextBlob? Blob, float Width, int Order,
    bool RightToLeft, int SourceOffset)
{
    public float Tracking => (float)Style.Tracking;
    public float Ascent => -Font.Metrics.Ascent;
    public float Descent => Font.Metrics.Descent;
    public bool IsNewline => Content == "\n";
    public bool IsSpace => !IsNewline && string.IsNullOrWhiteSpace(Content) && Content != "\u00A0";
    private bool Cjk => (int)Content[0] is >= 0x2E80 and <= 0x9FFF or >= 0xAC00 and <= 0xD7AF or >= 0xF900 and <= 0xFAFF;

    public bool CanBreakBefore(TextCluster next)
    {
        if (next.IsSpace || "，。、；：！？…）】》〉」』’”)]}!?,.;:".Contains(next.Content[0]) ||
            "（【《〈「『‘“([{".Contains(Content[^1]))
        {
            return false;
        }
        return IsSpace || Content[^1] is '-' or '/' or '\u2010' or '\u200B' || Cjk || next.Cjk;
    }
}
