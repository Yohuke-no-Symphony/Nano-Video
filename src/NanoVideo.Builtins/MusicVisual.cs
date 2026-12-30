using NanoVideo.Core;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>Describes a music layer independently of its renderer and editor.</summary>
public sealed record MusicVisual(string Kind, string Category, bool Spectrum = false, bool Notes = false,
    bool Arc = false, bool Scroll = false, bool SwitchLayout = false, bool Anchor = true)
{
    public static MusicVisual Stage { get; } = new("Stage", "Scenes", Spectrum: true, Anchor: false);
    public static MusicVisual Ring { get; } = new("Ring", "NodeSpectrum", Spectrum: true, Notes: true);
    public static MusicVisual Mirror { get; } = new("MirrorSpectrum", "NodeSpectrum", Spectrum: true, Notes: true, Arc: true);
    public static MusicVisual Bars { get; } = new("GroupedBars", "NodeNotes", Notes: true, Scroll: true, SwitchLayout: true);
    public static MusicVisual Lanes { get; } = new("Lanes", "NodeNotes", Notes: true, Arc: true, Scroll: true);

    public static ModuleCatalog<string, MusicVisual> Catalog { get; } = new(item => item.Kind,
        ("Music", [Stage, Ring, Mirror, Bars, Lanes]));

    public static IEnumerable<string> Kinds(string category) =>
        Catalog.All.Where(node => node.Category == category).Select(node => node.Kind);

    public IEnumerable<(NodePort Port, string? LabelId)> Ports()
    {
        if (Spectrum)
        {
            yield return (new("series", LanguageCatalog.DefaultText("PortData"), "Series", false), "PortData");
        }
        if (Notes)
        {
            yield return (new("notes", LanguageCatalog.DefaultText("NodeNotes"), "Notes", false), "NodeNotes");
        }
        if (Arc)
        {
            yield return (new("arc", LanguageCatalog.DefaultText("PortArc"), "Number", false), "PortArc");
        }
        yield return (new("layer", LanguageCatalog.DefaultText("SequenceLayer"), "Layer", true), "SequenceLayer");
    }
}
