namespace NanoVideo.Core.Projects;

// Text selection is stored in UTF-16 offsets snapped to complete grapheme boundaries.
public sealed record TextStyleOverride(int Start, int End, TextStyle Style, string[] Fields);
