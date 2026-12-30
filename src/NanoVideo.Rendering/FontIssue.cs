using NanoVideo.Localization;

namespace NanoVideo.Rendering;

/// <summary>A failed style or font reference, or a character missing from the entire fallback chain.</summary>
public sealed record FontIssue(Guid AssetId, int FaceIndex, int? Codepoint, string Text)
{
    public bool IsStyle { get; init; }
    public string Message => IsStyle ? LanguageCatalog.Format("RenderInvalidTextStyle", AssetId, Text) :
        Codepoint is { } scalar ? LanguageCatalog.Format("RenderMissingGlyph", $"U+{scalar:X4}", Text) :
        LanguageCatalog.Format("RenderInvalidFont", AssetId, FaceIndex, Text);
}
